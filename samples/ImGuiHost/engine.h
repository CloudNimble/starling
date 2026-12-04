// SPDX-License-Identifier: Apache-2.0
#pragma once

#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <condition_variable>
#include <deque>
#include <mutex>
#include <string>
#include <thread>
#include <utility>
#include <variant>
#include <vector>

#include <GLFW/glfw3.h>

#include "starling.h"

// Device pixels, as starling_render writes them.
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

// Coordinates and sizes are CSS pixels. `button` is a STARLING_BUTTON_* and `modifiers` are STARLING_MODIFIER_* bits.
struct Navigate { std::string url; };
struct Back {};
struct Forward {};
struct Reload {};
struct PointerDown { double x, y; int32_t button; uint32_t modifiers; };
struct PointerUp { double x, y; int32_t button; uint32_t modifiers; };
struct PointerMove { double x, y; };
struct Scroll { double x, y, delta_x, delta_y; };
// Fails until a page has loaded, so post it only after that.
struct Resize { int32_t width, height; };
struct DeviceScale { double device_pixels_per_css_pixel; };
struct TypeText { std::string utf8; };
struct PressKey { const char *dom_key; uint32_t modifiers; };
struct Advance {};
using Request = std::variant<Navigate, Back, Forward, Reload, PointerDown, PointerUp, PointerMove, Scroll, Resize,
                             DeviceScale, TypeText, PressKey, Advance>;

// Runs the session's calls on one thread, because every Starling call blocks.
class Engine {
public:
    Engine(int32_t width, int32_t height) : session_(starling_session_create(width, height)) {
        if (!session_) {
            // A failed create has no session to ask, so this is the one read of the calling thread's error.
            const char *error = starling_last_error();
            status_.error = error ? error : "unknown error";
            return;
        }
        worker_ = std::thread([this] { run(); });
    }

    ~Engine() {
        if (!session_) {
            return;
        }
        {
            std::lock_guard lock(mutex_);
            stop_ = true;
        }
        wake_.notify_one();
        // Destroy cancels the load in flight and waits for the worker's call. A call the worker starts later fails.
        starling_session_destroy(session_);
        worker_.join();
    }

    void post(Request request) {
        if (!session_) {
            return;
        }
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

    // Cancels the load in flight. Unlike the other session calls, this one runs on the caller's thread.
    void stop_load() { starling_stop(session_); }

    bool idle() {
        std::lock_guard lock(mutex_);
        return queue_.empty() && !busy_;
    }

    // Seconds to wait between timer ticks. A tick lays the page out again even when nothing changed, so the wait
    // grows while ticks bring no new frame.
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
        if (auto *scale = std::get_if<DeviceScale>(&last)) {
            *scale = std::get<DeviceScale>(next);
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

    void run() {
        Frame frame;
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
                    return;
                }
                std::visit([this](const auto &r) { apply(r); }, request);
            }
            if (stopping()) {
                return;
            }
            publish_page_state();

            // One render covers the whole batch. The engine can call a frame stale that paints the same pixels,
            // so only a frame that differs from the one shown counts as new.
            const int32_t stale = starling_needs_render(session_);
            bool changed = false;
            if (check("needs_render", stale < 0 ? -1 : 0) && stale == 1 && render(frame)) {
                changed = frame.width != shown_.width || frame.height != shown_.height || frame.rgba != shown_.rgba;
                if (changed) {
                    shown_ = frame;
                }
            }
            {
                std::lock_guard lock(mutex_);
                if (changed) {
                    advance_interval_ = kActiveInterval;
                    std::swap(frame, ready_);
                    frame_ready_ = true;
                } else {
                    advance_interval_ = std::min(advance_interval_ * 2, kIdleInterval);
                }
            }
            glfwPostEmptyEvent();
        }
    }

    bool stopping() {
        std::lock_guard lock(mutex_);
        return stop_;
    }

    void apply(const Navigate &r) { end_load(starling_navigate(session_, r.url.c_str())); }
    void apply(const Back &) { end_load(starling_back(session_)); }
    void apply(const Forward &) { end_load(starling_forward(session_)); }
    void apply(const Reload &) { end_load(starling_reload(session_)); }

    void apply(const PointerDown &r) {
        check("pointer_down", starling_pointer_down(session_, r.x, r.y, r.button, r.modifiers));
    }

    void apply(const PointerUp &r) {
        check("pointer_up", starling_pointer_up(session_, r.x, r.y, r.button, r.modifiers));
    }

    void apply(const PointerMove &r) { check("pointer_move", starling_pointer_move(session_, r.x, r.y)); }

    void apply(const Scroll &r) { check("scroll", starling_scroll(session_, r.x, r.y, r.delta_x, r.delta_y)); }

    void apply(const Resize &r) { check("resize", starling_resize(session_, r.width, r.height)); }

    void apply(const DeviceScale &r) {
        check("set_device_scale", starling_set_device_scale(session_, r.device_pixels_per_css_pixel));
    }

    void apply(const TypeText &r) {
        // The host forwards every typed character, so typing with no text control focused is routine.
        if (starling_type_text(session_, r.utf8.c_str()) != 0 &&
            starling_session_error_code(session_) != STARLING_ERROR_NO_TEXT_FOCUS) {
            std::fprintf(stderr, "type_text: %s\n", session_error().c_str());
        }
    }

    void apply(const PressKey &r) {
        check("press_key", starling_press_key_with_modifiers(session_, r.dom_key, r.modifiers));
    }

    void apply(const Advance &) { check("advance", starling_advance(session_)); }

    void end_load(int32_t result) {
        // The session keeps its last failure after a later success, so read it only when this load failed.
        std::string error;
        if (result != 0 && starling_session_error_code(session_) != STARLING_ERROR_STOPPED) {
            error = session_error();
        }
        page_loaded_ = page_loaded_ || result == 0;
        std::lock_guard lock(mutex_);
        loads_queued_--;
        status_.loading = loads_queued_ > 0;
        status_.error = std::move(error);
        status_.has_page = page_loaded_;
    }

    void publish_page_state() {
        std::string url = read_text(starling_url);
        std::string title = read_text(starling_title);
        const bool can_go_back = starling_can_go_back(session_) == 1;
        const bool can_go_forward = starling_can_go_forward(session_) == 1;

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

    std::string read_text(TextCall call) {
        std::string text(256, '\0');
        size_t length = 0;
        if (call(session_, text.data(), text.size(), &length) != 0) {
            if (length < text.size()) {
                return {};
            }
            text.resize(length + 1);
            if (call(session_, text.data(), text.size(), &length) != 0) {
                return {};
            }
        }
        text.resize(length);
        return text;
    }

    bool render(Frame &frame) {
        int32_t width = 0;
        int32_t height = 0;
        if (!check("frame_size", starling_frame_size(session_, &width, &height))) {
            return false;
        }
        frame.rgba.resize(static_cast<size_t>(width) * height * 4);
        return check("render",
                     starling_render(session_, frame.rgba.data(), frame.rgba.size(), &frame.width, &frame.height));
    }

    // Reads the failure at once: the next failed call on the session replaces it.
    bool check(const char *call, int32_t result) {
        if (result != 0) {
            std::fprintf(stderr, "%s: %s\n", call, session_error().c_str());
        }
        return result == 0;
    }

    std::string session_error() { return read_text(starling_session_error); }

    std::mutex mutex_;
    std::condition_variable wake_;
    std::deque<Request> queue_;
    PageStatus status_;
    Frame ready_;
    int loads_queued_ = 0;
    bool frame_ready_ = false;
    bool busy_ = true;
    bool stop_ = false;

    static constexpr double kActiveInterval = 1.0 / 30.0;
    static constexpr double kIdleInterval = 1.0;
    double advance_interval_ = kActiveInterval;

    // NULL when the session could not be created. Then no worker runs.
    starling_session *const session_;
    // Worker-thread state.
    Frame shown_;
    bool page_loaded_ = false;
    std::thread worker_;
};
