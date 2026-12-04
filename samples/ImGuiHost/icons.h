// SPDX-License-Identifier: Apache-2.0
#pragma once

#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstdlib>
#include <utility>
#include <vector>

#include "imgui.h"

// Chrome icons as SVG path data on a 16x16 grid, copied from samples/MauiBrowser/Theme.cs.
namespace icon_data {
inline constexpr char kBack[] = "M9.5 3.5 5 8l4.5 4.5";
inline constexpr char kForward[] = "M6.5 3.5 11 8l-4.5 4.5";
inline constexpr char kReload[] = "M13 8a5 5 0 1 1-1.5-3.5M13 3v2h-2";
inline constexpr char kStop[] = "M4.5 4.5h7v7h-7z";
inline constexpr char kLock[] = "M4.5 7V5.5a3.5 3.5 0 0 1 7 0V7M3.5 7h9v6h-9z";
inline constexpr char kShield[] = "M8 1.5 13 3v5c0 3-2.5 5.5-5 6.5C5.5 13.5 3 11 3 8V3l5-1.5Z";
} // namespace icon_data

struct IconStroke {
    std::vector<ImVec2> points;
    bool closed = false;
};

// One polyline per subpath, in grid units.
using Icon = std::vector<IconStroke>;

// Reads the path commands M, L, H, V, C, A and Z in absolute and relative form.
class IconParser {
public:
    static Icon parse(const char *data) {
        IconParser parser(data);
        parser.run();
        return std::move(parser.icon_);
    }

private:
    explicit IconParser(const char *data) : at_(data) {}

    void run() {
        char command = 0;
        for (;;) {
            skip_separators();
            if (*at_ == '\0') {
                return;
            }
            if (std::isalpha(static_cast<unsigned char>(*at_))) {
                command = *at_++;
            } else if (command == 'M') {
                // Coordinate pairs after a move-to are line-tos.
                command = 'L';
            } else if (command == 'm') {
                command = 'l';
            } else if (command == 0) {
                return;
            }

            const bool relative = std::islower(static_cast<unsigned char>(command)) != 0;
            switch (std::toupper(static_cast<unsigned char>(command))) {
            case 'M':
                current_ = point(relative);
                start_ = current_;
                icon_.push_back({{current_}, false});
                break;
            case 'L':
                line_to(point(relative));
                break;
            case 'H': {
                const float x = number();
                line_to(ImVec2(relative ? current_.x + x : x, current_.y));
                break;
            }
            case 'V': {
                const float y = number();
                line_to(ImVec2(current_.x, relative ? current_.y + y : y));
                break;
            }
            case 'C': {
                // Every control point of a relative curve is offset from the curve's start.
                const ImVec2 from = current_;
                const ImVec2 c1 = point(relative, from);
                const ImVec2 c2 = point(relative, from);
                const ImVec2 to = point(relative, from);
                cubic_to(from, c1, c2, to);
                break;
            }
            case 'A': {
                const float rx = number();
                const float ry = number();
                const float rotation = number();
                const bool large = flag();
                const bool sweep = flag();
                arc_to(rx, ry, rotation, large, sweep, point(relative));
                break;
            }
            case 'Z':
                if (!icon_.empty()) {
                    icon_.back().closed = true;
                }
                current_ = start_;
                break;
            default:
                return;
            }
        }
    }

    void skip_separators() {
        while (*at_ == ' ' || *at_ == ',' || *at_ == '\t' || *at_ == '\n') {
            at_++;
        }
    }

    // strtof stops at the next sign or second decimal point, which is how packed numbers split.
    float number() {
        skip_separators();
        char *end = nullptr;
        const float value = std::strtof(at_, &end);
        at_ = end == at_ ? at_ + (*at_ != '\0') : end;
        return value;
    }

    // An arc flag is one digit and may touch the number after it.
    bool flag() {
        skip_separators();
        return *at_ != '\0' && *at_++ == '1';
    }

    ImVec2 point(bool relative) { return point(relative, current_); }

    ImVec2 point(bool relative, ImVec2 base) {
        const float x = number();
        const float y = number();
        return relative ? ImVec2(base.x + x, base.y + y) : ImVec2(x, y);
    }

    void line_to(ImVec2 to) {
        if (icon_.empty() || icon_.back().closed) {
            icon_.push_back({{current_}, false});
        }
        icon_.back().points.push_back(to);
        current_ = to;
    }

    void cubic_to(ImVec2 p0, ImVec2 p1, ImVec2 p2, ImVec2 p3) {
        const int steps = 16;
        for (int i = 1; i <= steps; i++) {
            const float t = static_cast<float>(i) / steps;
            const float u = 1 - t;
            const float a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            line_to(ImVec2(a * p0.x + b * p1.x + c * p2.x + d * p3.x, a * p0.y + b * p1.y + c * p2.y + d * p3.y));
        }
    }

    // SVG endpoint-to-centre arc conversion.
    void arc_to(float rx, float ry, float rotation_degrees, bool large, bool sweep, ImVec2 to) {
        const ImVec2 from = current_;
        rx = std::fabs(rx);
        ry = std::fabs(ry);
        if (rx == 0 || ry == 0 || (from.x == to.x && from.y == to.y)) {
            line_to(to);
            return;
        }

        const float pi = 3.14159265358979f;
        const float phi = rotation_degrees * pi / 180;
        const float cos_phi = std::cos(phi), sin_phi = std::sin(phi);
        const float dx = (from.x - to.x) / 2, dy = (from.y - to.y) / 2;
        const float x1 = cos_phi * dx + sin_phi * dy;
        const float y1 = -sin_phi * dx + cos_phi * dy;

        const float lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if (lambda > 1) {
            rx *= std::sqrt(lambda);
            ry *= std::sqrt(lambda);
        }
        const float numerator = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
        const float denominator = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        // A chord as long as the diameter leaves a tiny negative here.
        const float scale = std::sqrt(std::max(0.0f, numerator / denominator)) * (large == sweep ? -1.0f : 1.0f);
        const float cx1 = scale * rx * y1 / ry;
        const float cy1 = -scale * ry * x1 / rx;
        const float cx = cos_phi * cx1 - sin_phi * cy1 + (from.x + to.x) / 2;
        const float cy = sin_phi * cx1 + cos_phi * cy1 + (from.y + to.y) / 2;

        const float start = std::atan2((y1 - cy1) / ry, (x1 - cx1) / rx);
        float delta = std::atan2((-y1 - cy1) / ry, (-x1 - cx1) / rx) - start;
        if (!sweep && delta > 0) {
            delta -= 2 * pi;
        } else if (sweep && delta < 0) {
            delta += 2 * pi;
        }

        const int steps = std::max(1, static_cast<int>(std::ceil(std::fabs(delta) / (pi / 16))));
        for (int i = 1; i < steps; i++) {
            const float angle = start + delta * i / steps;
            const float ex = rx * std::cos(angle), ey = ry * std::sin(angle);
            line_to(ImVec2(cx + cos_phi * ex - sin_phi * ey, cy + sin_phi * ex + cos_phi * ey));
        }
        line_to(to);
    }

    const char *at_;
    Icon icon_;
    ImVec2 current_{0, 0};
    ImVec2 start_{0, 0};
};

// Strokes the icon with its grid origin at `origin` and one grid unit equal to `scale` pixels.
inline void draw_icon(ImDrawList *draw, const Icon &icon, ImVec2 origin, float scale, ImU32 color) {
    const float thickness = 1.5f * scale;
    std::vector<ImVec2> points;
    for (const IconStroke &stroke : icon) {
        points.clear();
        for (ImVec2 p : stroke.points) {
            points.emplace_back(origin.x + p.x * scale, origin.y + p.y * scale);
        }
        draw->AddPolyline(points.data(), static_cast<int>(points.size()), color,
                          stroke.closed ? ImDrawFlags_Closed : ImDrawFlags_None, thickness);
        const bool opaque = (color >> IM_COL32_A_SHIFT) == 0xFF;
        if (!stroke.closed && !points.empty() && opaque) {
            // Dear ImGui lines end square. A dot on each end stands in for a round cap.
            // A translucent dot would show as a darker spot where it overlaps the line.
            draw->AddCircleFilled(points.front(), thickness / 2, color);
            draw->AddCircleFilled(points.back(), thickness / 2, color);
        }
    }
}
