// SPDX-License-Identifier: Apache-2.0
#include <algorithm>
#include <cctype>
#include <cfloat>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <iterator>
#include <string>
#include <string_view>

#include <OpenGL/gl3.h>
#include <GLFW/glfw3.h>

#include "imgui.h"
#include "imgui_impl_glfw.h"
#include "imgui_impl_opengl3.h"

#include "engine.h"
#include "icons.h"

namespace {

// Colours and sizes follow samples/MauiBrowser/Theme.cs, AddressBar.cs, IconButton.cs and BrowserPage.cs.
constexpr ImU32 kBg = IM_COL32(0x18, 0x17, 0x1a, 255);
constexpr ImU32 kSurface = IM_COL32(0x23, 0x22, 0x25, 255);
constexpr ImU32 kHover = IM_COL32(255, 255, 255, 10);
constexpr ImU32 kPress = IM_COL32(255, 255, 255, 18);
constexpr ImU32 kHair = IM_COL32(255, 255, 255, 26);
constexpr ImU32 kStrong = IM_COL32(255, 255, 255, 56);
constexpr ImU32 kText = IM_COL32(0xec, 0xec, 0xec, 255);
constexpr ImU32 kText2 = IM_COL32(0xb8, 0xb6, 0xb3, 255);
constexpr ImU32 kMuted = IM_COL32(0x82, 0x80, 0x7c, 255);
constexpr ImU32 kFaint = IM_COL32(0x58, 0x56, 0x5a, 255);
constexpr ImU32 kAccent = IM_COL32(0x7e, 0xc5, 0x9e, 255);
constexpr ImU32 kAccentBg = IM_COL32(126, 197, 158, 36);
constexpr ImU32 kSelection = IM_COL32(126, 197, 158, 90);
constexpr ImU32 kErr = IM_COL32(0xef, 0x6f, 0x7a, 255);

constexpr float kToolbarHeight = 58;
constexpr float kToolbarPadding = 16;
constexpr float kToolbarGap = 14;
constexpr float kButtonSize = 34;
constexpr float kButtonSpacing = 2;
constexpr float kButtonRadius = 9;
constexpr float kIconSize = 16;
constexpr float kDisabledOpacity = 0.35f;
constexpr float kWellHeight = 38;
constexpr float kWellRadius = 10;
constexpr float kHaloWidth = 3;
constexpr float kHaloRadius = 13;
constexpr float kSecuritySlot = 38;
constexpr float kAddressTextInset = 4;
constexpr float kAddressEndInset = 10;
constexpr float kAddressFontSize = 13;
constexpr float kErrorFontSize = 12;
constexpr float kErrorPaddingX = 16;
constexpr float kErrorPaddingY = 8;

// Dear ImGui sizes a font by its ascent-to-descent height. For Geist that height is 1.3 em.
constexpr float kGeistHeightPerEm = 1.3f;

constexpr double kWheelStepCssPixels = 40.0;

struct PointerButton {
    ImGuiMouseButton mouse;
    int32_t button;
};

constexpr PointerButton kPointerButtons[] = {
    {ImGuiMouseButton_Left, STARLING_BUTTON_PRIMARY},
    {ImGuiMouseButton_Right, STARLING_BUTTON_SECONDARY},
    {ImGuiMouseButton_Middle, STARLING_BUTTON_MIDDLE},
};

struct KeyName {
    ImGuiKey key;
    const char *dom_key;
};

constexpr KeyName kKeys[] = {
    {ImGuiKey_Enter, "Enter"},          {ImGuiKey_KeypadEnter, "Enter"},   {ImGuiKey_Backspace, "Backspace"},
    {ImGuiKey_Tab, "Tab"},              {ImGuiKey_LeftArrow, "ArrowLeft"}, {ImGuiKey_RightArrow, "ArrowRight"},
    {ImGuiKey_UpArrow, "ArrowUp"},      {ImGuiKey_DownArrow, "ArrowDown"},
};

ImVec2 operator+(ImVec2 a, ImVec2 b) { return ImVec2(a.x + b.x, a.y + b.y); }

ImU32 with_opacity(ImU32 color, float opacity) {
    const ImU32 alpha = static_cast<ImU32>(((color >> IM_COL32_A_SHIFT) & 0xFF) * opacity);
    return (color & ~IM_COL32_A_MASK) | (alpha << IM_COL32_A_SHIFT);
}

// Layout units per CSS pixel. Dear ImGui lays out in window coordinates, which macOS already scales.
float ui_scale(GLFWwindow *window) {
    float content_x = 1, content_y = 1;
    glfwGetWindowContentScale(window, &content_x, &content_y);
    int window_width = 0, window_height = 0, framebuffer_width = 0, framebuffer_height = 0;
    glfwGetWindowSize(window, &window_width, &window_height);
    glfwGetFramebufferSize(window, &framebuffer_width, &framebuffer_height);
    if (window_width <= 0 || framebuffer_width <= 0) {
        return 1;
    }
    return content_x * static_cast<float>(window_width) / static_cast<float>(framebuffer_width);
}

// Framebuffer pixels per layout unit.
float framebuffer_scale(GLFWwindow *window) {
    int window_width = 0, window_height = 0, framebuffer_width = 0, framebuffer_height = 0;
    glfwGetWindowSize(window, &window_width, &window_height);
    glfwGetFramebufferSize(window, &framebuffer_width, &framebuffer_height);
    if (window_width <= 0 || framebuffer_width <= 0) {
        return 1;
    }
    return static_cast<float>(framebuffer_width) / static_cast<float>(window_width);
}

uint32_t held_modifiers(const ImGuiIO &io) {
    // Dear ImGui swaps Control and Command on macOS. The page gets the keys as the keyboard labels them.
    const bool control = io.ConfigMacOSXBehaviors ? io.KeySuper : io.KeyCtrl;
    const bool meta = io.ConfigMacOSXBehaviors ? io.KeyCtrl : io.KeySuper;
    return (io.KeyShift ? STARLING_MODIFIER_SHIFT : 0) | (control ? STARLING_MODIFIER_CONTROL : 0) |
           (io.KeyAlt ? STARLING_MODIFIER_ALT : 0) | (meta ? STARLING_MODIFIER_META : 0);
}

ImFont *load_font(const char *file) {
    const std::string path = std::string(STARLING_FONT_DIR) + "/" + file;
    if (std::FILE *probe = std::fopen(path.c_str(), "rb")) {
        std::fclose(probe);
        return ImGui::GetIO().Fonts->AddFontFromFileTTF(path.c_str());
    }
    std::fprintf(stderr, "font not found: %s\n", path.c_str());
    return ImGui::GetIO().Fonts->AddFontDefault();
}

void upload(GLuint texture, const Frame &frame, int32_t &texture_width, int32_t &texture_height) {
    glBindTexture(GL_TEXTURE_2D, texture);
    glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
    if (frame.width != texture_width || frame.height != texture_height) {
        glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, frame.width, frame.height, 0, GL_RGBA, GL_UNSIGNED_BYTE,
                     frame.rgba.data());
        texture_width = frame.width;
        texture_height = frame.height;
    } else {
        glTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, frame.width, frame.height, GL_RGBA, GL_UNSIGNED_BYTE,
                        frame.rgba.data());
    }
}

void append_utf8(std::string &out, uint32_t c) {
    if (c < 0x80) {
        out += static_cast<char>(c);
    } else if (c < 0x800) {
        out += static_cast<char>(0xC0 | (c >> 6));
        out += static_cast<char>(0x80 | (c & 0x3F));
    } else if (c < 0x10000) {
        out += static_cast<char>(0xE0 | (c >> 12));
        out += static_cast<char>(0x80 | ((c >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (c & 0x3F));
    } else {
        out += static_cast<char>(0xF0 | (c >> 18));
        out += static_cast<char>(0x80 | ((c >> 12) & 0x3F));
        out += static_cast<char>(0x80 | ((c >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (c & 0x3F));
    }
}

bool starts_with_no_case(std::string_view text, std::string_view prefix) {
    return text.size() >= prefix.size() &&
           std::equal(prefix.begin(), prefix.end(), text.begin(),
                      [](char a, char b) { return std::tolower(static_cast<unsigned char>(b)) == a; });
}

std::string_view trim(std::string_view text) {
    const char *spaces = " \t\r\n";
    const size_t first = text.find_first_not_of(spaces);
    if (first == std::string_view::npos) {
        return {};
    }
    return text.substr(first, text.find_last_not_of(spaces) - first + 1);
}

// Text without a scheme is taken as an https address. An absolute file path becomes a file URL.
std::string to_url(std::string_view text) {
    if (starts_with_no_case(text, "http://") || starts_with_no_case(text, "https://") ||
        starts_with_no_case(text, "file://")) {
        return std::string(text);
    }
    if (text.front() == '/') {
        return "file://" + std::string(text);
    }
    return "https://" + std::string(text);
}

struct UrlSegments {
    std::string_view scheme;
    std::string_view host;
    std::string_view path;
};

// A file URL, or text that is not a URL, comes back whole in `host`.
UrlSegments split_url(std::string_view url) {
    const size_t scheme_end = url.find("://");
    const bool has_scheme = scheme_end != std::string_view::npos && scheme_end > 0 &&
                            std::all_of(url.begin(), url.begin() + scheme_end, [](unsigned char c) {
                                return std::isalnum(c) || c == '+' || c == '-' || c == '.';
                            });
    if (!has_scheme || starts_with_no_case(url, "file://")) {
        return {{}, url, {}};
    }
    const size_t host_start = scheme_end + 3;
    const size_t host_end = std::min(url.find_first_of("/?#", host_start), url.size());
    std::string_view path = url.substr(host_end);
    if (path == "/") {
        path = {};
    }
    return {url.substr(0, host_start), url.substr(host_start, host_end - host_start), path};
}

struct Chrome {
    ImFont *mono = nullptr;
    Icon back = IconParser::parse(icon_data::kBack);
    Icon forward = IconParser::parse(icon_data::kForward);
    Icon reload = IconParser::parse(icon_data::kReload);
    Icon stop = IconParser::parse(icon_data::kStop);
    Icon lock = IconParser::parse(icon_data::kLock);
    Icon shield = IconParser::parse(icon_data::kShield);

    char address[4096] = "";
    // The URL the address text was last filled from.
    std::string address_url;
    bool editing = false;
    bool focus_address = false;
    bool address_focused = false;
};

bool icon_button(const char *id, const Icon &icon, ImVec2 position, float scale, bool enabled) {
    ImDrawList *draw = ImGui::GetWindowDrawList();
    const ImVec2 size(kButtonSize * scale, kButtonSize * scale);
    ImGui::SetCursorScreenPos(position);
    bool clicked = false;
    if (enabled) {
        clicked = ImGui::InvisibleButton(id, size);
        if (ImGui::IsItemActive()) {
            draw->AddRectFilled(position, position + size, kPress, kButtonRadius * scale);
        } else if (ImGui::IsItemHovered()) {
            draw->AddRectFilled(position, position + size, kHover, kButtonRadius * scale);
        }
    } else {
        ImGui::Dummy(size);
    }
    const float inset = (kButtonSize - kIconSize) / 2 * scale;
    draw_icon(draw, icon, position + ImVec2(inset, inset), scale,
              enabled ? kText2 : with_opacity(kText2, kDisabledOpacity));
    return clicked;
}

// Draws the address well between left and right. Returns the URL to load when the user submits one.
std::string address_bar(Chrome &chrome, const std::string &url, float left, float right, float scale) {
    ImDrawList *draw = ImGui::GetWindowDrawList();
    const float halo = kHaloWidth * scale;
    const float top = (kToolbarHeight - kWellHeight) / 2 * scale;
    const ImVec2 well_min(left + halo, top);
    const ImVec2 well_max(right - halo, top + kWellHeight * scale);

    if (url != chrome.address_url) {
        chrome.address_url = url;
        // Leave the text alone while the user is typing.
        if (!chrome.address_focused) {
            std::snprintf(chrome.address, sizeof chrome.address, "%s", url.c_str());
        }
    }

    const bool hovered = ImGui::IsMouseHoveringRect(well_min, well_max);
    if (chrome.address_focused) {
        draw->AddRectFilled(ImVec2(left, top - halo), ImVec2(right, well_max.y + halo), kAccentBg,
                            kHaloRadius * scale);
    }
    draw->AddRectFilled(well_min, well_max, kSurface, kWellRadius * scale);
    draw->AddRect(well_min, well_max, chrome.address_focused ? kAccent : hovered ? kStrong : kHair,
                  kWellRadius * scale, ImDrawFlags_None, scale);

    if (!url.empty()) {
        const bool secure = starts_with_no_case(url, "https://");
        const ImVec2 icon_at(well_min.x + (kSecuritySlot - kIconSize) / 2 * scale,
                             well_min.y + (kWellHeight - kIconSize) / 2 * scale);
        draw_icon(draw, secure ? chrome.lock : chrome.shield, icon_at, scale, secure ? kAccent : kMuted);
    }

    const float font_size = kAddressFontSize * kGeistHeightPerEm * scale;
    const float text_left = well_min.x + (kSecuritySlot + kAddressTextInset) * scale;
    const float text_right = well_max.x - kAddressEndInset * scale;
    const float text_inset_y = (kWellHeight * scale - font_size) / 2;
    std::string submitted;

    ImGui::PushFont(chrome.mono, font_size);
    if (chrome.editing || url.empty()) {
        ImGui::PushStyleVar(ImGuiStyleVar_FramePadding, ImVec2(0, text_inset_y));
        ImGui::PushStyleVar(ImGuiStyleVar_FrameBorderSize, 0);
        ImGui::PushStyleColor(ImGuiCol_FrameBg, 0);
        ImGui::PushStyleColor(ImGuiCol_Text, kText);
        ImGui::PushStyleColor(ImGuiCol_TextSelectedBg, kSelection);
        ImGui::SetCursorScreenPos(ImVec2(text_left, well_min.y));
        ImGui::SetNextItemWidth(text_right - text_left);
        if (chrome.focus_address) {
            chrome.focus_address = false;
            ImGui::SetKeyboardFocusHere();
        }
        const bool entered = ImGui::InputText("##address", chrome.address, sizeof chrome.address,
                                              ImGuiInputTextFlags_EnterReturnsTrue | ImGuiInputTextFlags_AutoSelectAll);
        chrome.address_focused = ImGui::IsItemActive();
        if (entered) {
            const std::string_view text = trim(chrome.address);
            if (!text.empty()) {
                submitted = to_url(text);
            }
        }
        // Focus arrives a frame after it is asked for, so "not active" alone would end the edit at once.
        if (ImGui::IsItemDeactivated()) {
            chrome.editing = false;
            std::snprintf(chrome.address, sizeof chrome.address, "%s",
                          submitted.empty() ? url.c_str() : submitted.c_str());
        }
        ImGui::PopStyleColor(3);
        ImGui::PopStyleVar(2);
    } else {
        chrome.address_focused = false;
        const UrlSegments segments = split_url(url);
        ImVec2 at(text_left, well_min.y + text_inset_y);
        draw->PushClipRect(ImVec2(text_left, well_min.y), ImVec2(text_right, well_max.y), true);
        const auto run = [&](std::string_view text, ImU32 color) {
            if (text.empty()) {
                return;
            }
            const char *end = text.data() + text.size();
            draw->AddText(chrome.mono, font_size, at, color, text.data(), end);
            at.x += chrome.mono->CalcTextSizeA(font_size, FLT_MAX, 0, text.data(), end).x;
        };
        run(segments.scheme, kFaint);
        run(segments.host, kText);
        run(segments.path, kMuted);
        draw->PopClipRect();
    }
    ImGui::PopFont();

    if (hovered && ImGui::IsMouseClicked(ImGuiMouseButton_Left) && !chrome.address_focused) {
        chrome.editing = true;
        chrome.focus_address = true;
    }
    return submitted;
}

// Returns the height the row took.
float error_row(const Chrome &chrome, const std::string &error, float top, float width, float scale) {
    if (error.empty()) {
        return 0;
    }
    const float font_size = kErrorFontSize * kGeistHeightPerEm * scale;
    const float wrap = std::max(1.0f, width - 2 * kErrorPaddingX * scale);
    const char *end = error.c_str() + error.size();
    const ImVec2 size = chrome.mono->CalcTextSizeA(font_size, FLT_MAX, wrap, error.c_str(), end);
    ImGui::GetWindowDrawList()->AddText(chrome.mono, font_size,
                                        ImVec2(kErrorPaddingX * scale, top + kErrorPaddingY * scale), kErr,
                                        error.c_str(), end, wrap);
    return size.y + 2 * kErrorPaddingY * scale;
}

} // namespace

int main(int argc, char **argv) {
    const std::string start_url = argc > 1 && argv[1][0] != '\0' ? to_url(argv[1]) : "";

    if (!glfwInit()) {
        std::fprintf(stderr, "glfwInit failed\n");
        return 1;
    }
    glfwWindowHint(GLFW_CONTEXT_VERSION_MAJOR, 3);
    glfwWindowHint(GLFW_CONTEXT_VERSION_MINOR, 2);
    glfwWindowHint(GLFW_OPENGL_PROFILE, GLFW_OPENGL_CORE_PROFILE);
    glfwWindowHint(GLFW_OPENGL_FORWARD_COMPAT, GLFW_TRUE);
    GLFWwindow *window = glfwCreateWindow(1280, 860, "Starling", nullptr, nullptr);
    if (!window) {
        std::fprintf(stderr, "glfwCreateWindow failed\n");
        glfwTerminate();
        return 1;
    }
    glfwMakeContextCurrent(window);
    glfwSwapInterval(1);

    IMGUI_CHECKVERSION();
    ImGui::CreateContext();
    ImGuiIO &io = ImGui::GetIO();
    io.IniFilename = nullptr;
    ImGui_ImplGlfw_InitForOpenGL(window, true);
    ImGui_ImplOpenGL3_Init("#version 150");

    Chrome chrome;
    io.FontDefault = load_font("Geist-Variable.ttf");
    chrome.mono = load_font("GeistMono-Variable.ttf");
    chrome.editing = start_url.empty();
    chrome.focus_address = start_url.empty();

    GLuint texture = 0;
    glGenTextures(1, &texture);
    glBindTexture(GL_TEXTURE_2D, texture);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    int32_t texture_width = 0;
    int32_t texture_height = 0;

    {
        // A session takes no resize before its first load, so it starts at the page area's size in CSS pixels.
        int window_width = 0;
        int window_height = 0;
        glfwGetWindowSize(window, &window_width, &window_height);
        const float start_scale = ui_scale(window);
        int32_t page_width = std::max(1, static_cast<int32_t>(window_width / start_scale));
        int32_t page_height = std::max(1, static_cast<int32_t>(window_height / start_scale - kToolbarHeight));
        double device_scale = start_scale * framebuffer_scale(window);
        Engine engine(page_width, page_height);
        engine.post(DeviceScale{device_scale});
        if (!start_url.empty()) {
            engine.post(Navigate{start_url});
        }

        Frame frame;
        ImVec2 pointer(-1, -1);
        bool pointer_held[std::size(kPointerButtons)] = {};
        std::string window_title;
        double last_advance = 0;
        while (!glfwWindowShouldClose(window)) {
            glfwPollEvents();
            if (engine.take_frame(frame)) {
                upload(texture, frame, texture_width, texture_height);
            }
            const PageStatus status = engine.status();

            const std::string_view page_title = trim(status.title);
            const std::string title = !page_title.empty() ? std::string(page_title)
                                      : !status.url.empty() ? status.url
                                      : "Starling";
            if (title != window_title) {
                window_title = title;
                glfwSetWindowTitle(window, title.c_str());
            }

            ImGui_ImplOpenGL3_NewFrame();
            ImGui_ImplGlfw_NewFrame();
            ImGui::NewFrame();

            const float scale = ui_scale(window);
            const float texels_per_unit = framebuffer_scale(window);
            if (const double device = scale * texels_per_unit; device != device_scale) {
                device_scale = device;
                engine.post(DeviceScale{device});
            }
            const uint32_t modifiers = held_modifiers(io);
            ImGui::SetNextWindowPos(ImVec2(0, 0));
            ImGui::SetNextWindowSize(io.DisplaySize);
            ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, ImVec2(0, 0));
            ImGui::PushStyleVar(ImGuiStyleVar_WindowBorderSize, 0);
            ImGui::PushStyleVar(ImGuiStyleVar_WindowRounding, 0);
            ImGui::PushStyleColor(ImGuiCol_WindowBg, kBg);
            ImGui::Begin("##browser", nullptr,
                         ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_NoMove | ImGuiWindowFlags_NoSavedSettings |
                             ImGuiWindowFlags_NoScrollWithMouse | ImGuiWindowFlags_NoBringToFrontOnFocus);

            // Sampled before the address bar runs, so the Enter that submits an address stays out of the page.
            const bool page_has_keyboard = !chrome.address_focused && !chrome.focus_address;

            const float button_top = (kToolbarHeight - kButtonSize) / 2 * scale;
            const float button_step = (kButtonSize + kButtonSpacing) * scale;
            float x = kToolbarPadding * scale;
            if (icon_button("##back", chrome.back, ImVec2(x, button_top), scale, status.can_go_back)) {
                engine.post(Back{});
            }
            x += button_step;
            if (icon_button("##forward", chrome.forward, ImVec2(x, button_top), scale, status.can_go_forward)) {
                engine.post(Forward{});
            }
            x += button_step;
            if (icon_button("##reload", status.loading ? chrome.stop : chrome.reload, ImVec2(x, button_top), scale,
                            status.loading || status.has_page)) {
                if (status.loading) {
                    engine.stop_load();
                } else {
                    engine.post(Reload{});
                }
            }
            x += kButtonSize * scale + kToolbarGap * scale;

            const std::string submitted =
                address_bar(chrome, status.url, x, io.DisplaySize.x - kToolbarPadding * scale, scale);
            if (!submitted.empty()) {
                engine.post(Navigate{submitted});
            }

            float page_top = kToolbarHeight * scale;
            page_top += error_row(chrome, status.error, page_top, io.DisplaySize.x, scale);
            // The image maps one texel to one framebuffer pixel only from a whole-pixel origin.
            page_top = std::ceil(page_top * texels_per_unit) / texels_per_unit;

            const ImVec2 shown(io.DisplaySize.x, io.DisplaySize.y - page_top);
            const int32_t width = static_cast<int32_t>(shown.x / scale);
            const int32_t height = static_cast<int32_t>(shown.y / scale);
            if (status.has_page && width > 0 && height > 0 && (width != page_width || height != page_height)) {
                page_width = width;
                page_height = height;
                engine.post(Resize{width, height});
            }

            bool hovered = false;
            if (status.has_page && texture_width > 0 && width > 0 && height > 0) {
                ImGui::SetCursorScreenPos(ImVec2(0, page_top));
                ImGui::Image(static_cast<ImTextureID>(texture),
                             ImVec2(texture_width / texels_per_unit, texture_height / texels_per_unit));
                hovered = ImGui::IsItemHovered();
            }

            // A held button keeps the pointer on the page, so a drag that leaves the image still ends there.
            const bool held = std::any_of(std::begin(pointer_held), std::end(pointer_held), [](bool b) { return b; });
            if ((hovered || held) && ImGui::IsMousePosValid()) {
                const ImVec2 at(io.MousePos.x / scale, (io.MousePos.y - page_top) / scale);
                if (at.x != pointer.x || at.y != pointer.y) {
                    pointer = at;
                    engine.post(PointerMove{at.x, at.y});
                }
            }
            for (size_t i = 0; i < std::size(kPointerButtons); i++) {
                const PointerButton &entry = kPointerButtons[i];
                if (hovered && ImGui::IsMouseClicked(entry.mouse)) {
                    pointer_held[i] = true;
                    engine.post(PointerDown{pointer.x, pointer.y, entry.button, modifiers});
                } else if (pointer_held[i] && ImGui::IsMouseReleased(entry.mouse)) {
                    pointer_held[i] = false;
                    engine.post(PointerUp{pointer.x, pointer.y, entry.button, modifiers});
                }
            }
            if (hovered && (io.MouseWheel != 0 || io.MouseWheelH != 0)) {
                engine.post(Scroll{pointer.x, pointer.y, -io.MouseWheelH * kWheelStepCssPixels,
                                   -io.MouseWheel * kWheelStepCssPixels});
            }

            if (status.has_page && page_has_keyboard) {
                std::string text;
                for (ImWchar c : io.InputQueueCharacters) {
                    append_utf8(text, c);
                }
                if (!text.empty()) {
                    engine.post(TypeText{std::move(text)});
                }
                for (const KeyName &entry : kKeys) {
                    if (ImGui::IsKeyPressed(entry.key)) {
                        engine.post(PressKey{entry.dom_key, modifiers});
                    }
                }
            }
            ImGui::End();
            ImGui::PopStyleColor();
            ImGui::PopStyleVar(3);

            // The engine reports no pending timers, so the host polls. Skip a tick while the worker is behind.
            const double now = glfwGetTime();
            if (status.has_page && now - last_advance >= engine.advance_interval() && engine.idle()) {
                last_advance = now;
                engine.post(Advance{});
            }

            ImGui::Render();
            int display_width = 0;
            int display_height = 0;
            glfwGetFramebufferSize(window, &display_width, &display_height);
            glViewport(0, 0, display_width, display_height);
            glClearColor(0.094f, 0.090f, 0.102f, 1.0f);
            glClear(GL_COLOR_BUFFER_BIT);
            ImGui_ImplOpenGL3_RenderDrawData(ImGui::GetDrawData());
            glfwSwapBuffers(window);
        }
    }

    glDeleteTextures(1, &texture);
    ImGui_ImplOpenGL3_Shutdown();
    ImGui_ImplGlfw_Shutdown();
    ImGui::DestroyContext();
    glfwDestroyWindow(window);
    glfwTerminate();
    return 0;
}
