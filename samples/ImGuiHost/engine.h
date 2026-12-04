// SPDX-License-Identifier: Apache-2.0
#pragma once

#include <algorithm>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <cstdint>
#include <cstdio>
#include <deque>
#include <mutex>
#include <string>
#include <thread>
#include <utility>
#include <variant>
#include <vector>

#include <GLFW/glfw3.h>

#include "starling.h"

struct Frame {
    std::vector<uint8_t> rgba;
    int32_t width = 0;
    int32_t height = 0;
};

// What the chrome shows about the page.
struct PageStatus {
    std::string url;
    std::string title;
    // Empty unless the last load failed.
    std::string error;
    bool can_go_back = false;
    bool can_go_forward = false;
    bool loading = false;
    bool has_page = false;
};

struct Navigate { std::string url; };
struct Back {};
struct Forward {};
struct Reload {};
struct Click { double x, y; };
struct PointerMove { double x, y; };
struct Scroll { double x, y, delta_x, delta_y; };
struct Resize { int32_t width, height; };
struct TypeText { std::string utf8; };
struct PressKey { const char *dom_key; };
struct Advance {};
using Request = std::variant<Navigate, Back, Forward, Reload, Click, PointerMove, Scroll, Resize, TypeText, PressKey, Advance>;

// Owns the session on one thread, because every Starling call blocks.
class Engine {
public:
    Engine(int32_t width, int32_t height) : worker_([this, width, height] { run(width, height); }) {}

    ~Engine() {
        {
            std::lock_guard lock(mutex_);
            stop_ = true;
        }
        wake_.notify_one();
        // A load can start between the flag and the first stop, so keep stopping until the worker is out.
        while (!worker_done_) {
            stop_load();
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
        worker_.join();
        starling_session_destroy(session_);
    }

    void post(Request request) {
        {
            std::lock_guard lock(mutex_);
            if (const auto *navigate = std::get_if<Navigate>(&request)) {
                status_.url = navigate->url;
                begin_load();
            } else if (std::holds_alternative<Back>(request) || std::holds_alternative<Forward>(request) ||
                       std::holds_alternative<Reload>(request)) {
                begin_load();
            }
            if (!std::holds_alternative<Advance>(request)) {
                advance_interval_ = kActiveInterval;
            }
            if (queue_.empty() || !merge(queue_.back(), request)) {
                queue_.push_back(std::move(request));
            }
        }
        wake_.notify_one();
    }

    // Cancels the load in flight. This is the one session call made off the worker thread.
    void stop_load() {
        if (starling_session *session = session_) {
            stop_requested_ = true;
            starling_stop(session);
        }
    }

    bool idle() {
        std::lock_guard lock(mutex_);
        return queue_.empty() && !busy_;
    }

    // Seconds to wait between timer ticks. It grows while the page paints the same frame.
    double advance_interval() {
        std::lock_guard lock(mutex_);
        return advance_interval_;
    }

    PageStatus status() {
        std::lock_guard lock(mutex_);
        return status_;
    }

    bool take_frame(Frame &out) {
        std::lock_guard lock(mutex_);
        if (!frame_ready_) {
            return false;
        }
        std::swap(out, ready_);
        frame_ready_ = false;
        return true;
    }

private:
    // Folds a request into the queued one before it, so a slow page cannot grow the queue without bound.
    static bool merge(Request &last, const Request &next) {
        if (last.index() != next.index()) {
            return false;
        }
        if (auto *move = std::get_if<PointerMove>(&last)) {
            *move = std::get<PointerMove>(next);
            return true;
        }
        if (auto *resize = std::get_if<Resize>(&last)) {
            *resize = std::get<Resize>(next);
            return true;
        }
        if (auto *scroll = std::get_if<Scroll>(&last)) {
            const Scroll &more = std::get<Scroll>(next);
            *scroll = Scroll{more.x, more.y, scroll->delta_x + more.delta_x, scroll->delta_y + more.delta_y};
            return true;
        }
        if (auto *text = std::get_if<TypeText>(&last)) {
            text->utf8 += std::get<TypeText>(next).utf8;
            return true;
        }
        return std::holds_alternative<Advance>(last);
    }

    // Call with mutex_ held.
    void begin_load() {
        loads_queued_++;
        status_.loading = true;
        status_.error.clear();
    }

    void run(int32_t width, int32_t height) {
        starling_session *session = starling_session_create(width, height);
        if (!session) {
            std::lock_guard lock(mutex_);
            status_.error = last_error();
            worker_done_ = true;
            return;
        }
        session_ = session;

        Frame frame;
        applied_ = wanted_ = Resize{width, height};
        frame_bytes_ = static_cast<size_t>(width) * height * 4;
        for (;;) {
            std::deque<Request> batch;
            {
                std::unique_lock lock(mutex_);
                busy_ = false;
                wake_.wait(lock, [this] { return stop_ || !queue_.empty(); });
                if (stop_) {
                    break;
                }
                batch.swap(queue_);
                busy_ = true;
            }

            for (const Request &request : batch) {
                if (stopping()) {
                    break;
                }
                std::visit([&](const auto &r) { apply(session, r); }, request);
            }
            publish_page_state(session);

            // One render covers the whole batch.
            if (page_loaded_ && render(session, frame)) {
                const size_t bytes = static_cast<size_t>(frame.width) * frame.height * 4;
                const bool repeated = frame.width == shown_width_ && frame.height == shown_height_ &&
                                      std::equal(shown_.begin(), shown_.end(), frame.rgba.begin());
                if (!repeated) {
                    shown_.assign(frame.rgba.begin(), frame.rgba.begin() + bytes);
                    shown_width_ = frame.width;
                    shown_height_ = frame.height;
                }
                std::lock_guard lock(mutex_);
                if (repeated) {
                    advance_interval_ = std::min(advance_interval_ * 2, kIdleInterval);
                } else {
                    advance_interval_ = kActiveInterval;
                    std::swap(frame, ready_);
                    frame_ready_ = true;
                }
            }
            glfwPostEmptyEvent();
        }
        worker_done_ = true;
    }

    bool stopping() {
        std::lock_guard lock(mutex_);
        return stop_;
    }

    void apply(starling_session *session, const Navigate &r) {
        stop_requested_ = false;
        end_load(session, starling_navigate(session, r.url.c_str()));
    }

    void apply(starling_session *session, const Back &) {
        stop_requested_ = false;
        end_load(session, starling_back(session));
    }

    void apply(starling_session *session, const Forward &) {
        stop_requested_ = false;
        end_load(session, starling_forward(session));
    }

    void apply(starling_session *session, const Reload &) {
        stop_requested_ = false;
        end_load(session, starling_reload(session));
    }

    void apply(starling_session *session, const Click &r) {
        check("click", starling_click(session, r.x, r.y));
    }

    void apply(starling_session *session, const PointerMove &r) {
        check("pointer_move", starling_pointer_move(session, r.x, r.y));
    }

    void apply(starling_session *session, const Scroll &r) {
        check("scroll", starling_scroll(session, r.x, r.y, r.delta_x, r.delta_y));
    }

    void apply(starling_session *session, const Resize &r) {
        wanted_ = r;
        fit_viewport(session);
    }

    // A session with no page rejects a resize, so the wanted size is applied again after each load.
    void fit_viewport(starling_session *session) {
        if (!page_loaded_ || (wanted_.width == applied_.width && wanted_.height == applied_.height)) {
            return;
        }
        if (check("resize", starling_resize(session, wanted_.width, wanted_.height))) {
            applied_ = wanted_;
            frame_bytes_ = static_cast<size_t>(wanted_.width) * wanted_.height * 4;
        }
    }

    void apply(starling_session *session, const TypeText &r) {
        // Typing with no focused text control fails by contract. That is not worth a log line.
        starling_type_text(session, r.utf8.c_str());
    }

    void apply(starling_session *session, const PressKey &r) {
        check("press_key", starling_press_key(session, r.dom_key));
    }

    void apply(starling_session *session, const Advance &) {
        check("advance", starling_advance(session));
    }

    void end_load(starling_session *session, int32_t result) {
        // A load the user stopped fails by design, so it shows no error.
        const bool stopped = stop_requested_.exchange(false);
        std::string error = result == 0 || stopped ? std::string() : last_error();
        page_loaded_ = page_loaded_ || result == 0;
        fit_viewport(session);
        std::lock_guard lock(mutex_);
        loads_queued_--;
        status_.loading = loads_queued_ > 0;
        status_.error = std::move(error);
        status_.has_page = page_loaded_;
    }

    void publish_page_state(starling_session *session) {
        std::string url = read_text(session, starling_url);
        std::string title = read_text(session, starling_title);
        const bool can_go_back = starling_can_go_back(session) == 1;
        const bool can_go_forward = starling_can_go_forward(session) == 1;

        std::lock_guard lock(mutex_);
        status_.title = std::move(title);
        status_.can_go_back = can_go_back;
        status_.can_go_forward = can_go_forward;
        // The address the user asked for stays up while it loads, and after a failure with no page to go back to.
        if (!status_.loading && page_loaded_) {
            status_.url = std::move(url);
        }
    }

    using TextCall = int32_t (*)(starling_session *, char *, size_t, size_t *);

    static std::string read_text(starling_session *session, TextCall call) {
        std::string text(256, '\0');
        size_t length = 0;
        if (call(session, text.data(), text.size(), &length) != 0) {
            if (length < text.size()) {
                return {};
            }
            text.resize(length + 1);
            if (call(session, text.data(), text.size(), &length) != 0) {
                return {};
            }
        }
        text.resize(length);
        return text;
    }

    bool render(starling_session *session, Frame &frame) {
        for (int attempt = 0; attempt < 2; attempt++) {
            // A render into a short buffer paints and then fails, so size the buffer first.
            if (frame.rgba.size() < frame_bytes_) {
                frame.rgba.resize(frame_bytes_);
            }
            if (starling_render(session, frame.rgba.data(), frame.rgba.size(), &frame.width, &frame.height) == 0) {
                return true;
            }
            size_t needed = static_cast<size_t>(frame.width) * frame.height * 4;
            if (needed <= frame.rgba.size()) {
                break;
            }
            frame_bytes_ = needed;
        }
        std::fprintf(stderr, "render: %s\n", last_error().c_str());
        return false;
    }

    static bool check(const char *call, int32_t result) {
        if (result != 0) {
            std::fprintf(stderr, "%s: %s\n", call, last_error().c_str());
        }
        return result == 0;
    }

    // The error text belongs to the calling thread, so read it on the worker.
    static std::string last_error() {
        const char *error = starling_last_error();
        return error ? error : "unknown error";
    }

    std::mutex mutex_;
    std::condition_variable wake_;
    std::deque<Request> queue_;
    PageStatus status_;
    Frame ready_;
    int loads_queued_ = 0;
    bool frame_ready_ = false;
    bool busy_ = true;
    bool stop_ = false;
    std::atomic<starling_session *> session_{nullptr};
    std::atomic<bool> stop_requested_{false};
    std::atomic<bool> worker_done_{false};

    static constexpr double kActiveInterval = 1.0 / 30.0;
    static constexpr double kIdleInterval = 1.0;
    double advance_interval_ = kActiveInterval;

    // Worker-thread state.
    std::vector<uint8_t> shown_;
    int32_t shown_width_ = 0;
    int32_t shown_height_ = 0;
    Resize wanted_{0, 0};
    Resize applied_{0, 0};
    bool page_loaded_ = false;
    size_t frame_bytes_ = 0;
    std::thread worker_;
};
