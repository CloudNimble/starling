// SPDX-License-Identifier: Apache-2.0
import CoreGraphics
import Foundation

/// Turns SVG path data into a `CGPath`. Handles M, L, H, V, C, S, A and Z in absolute and relative form.
enum SVGPath {
    static func parse(_ data: String) -> CGPath {
        var scanner = Scanner(data)
        let path = CGMutablePath()
        var current = CGPoint.zero
        var start = CGPoint.zero
        var lastControl: CGPoint?
        var command: Character = "M"

        while let next = scanner.nextCommand(after: command) {
            command = next
            let relative = command.isLowercase
            let origin = relative ? current : .zero
            var control: CGPoint?

            switch command.uppercased() {
            case "M":
                guard let point = scanner.point(from: origin) else { return path }
                path.move(to: point)
                current = point
                start = point
                // Coordinate pairs that follow a move are lines.
                command = relative ? "l" : "L"
            case "L":
                guard let point = scanner.point(from: origin) else { return path }
                path.addLine(to: point)
                current = point
            case "H":
                guard let x = scanner.number() else { return path }
                current.x = origin.x + x
                path.addLine(to: current)
            case "V":
                guard let y = scanner.number() else { return path }
                current.y = origin.y + y
                path.addLine(to: current)
            case "C":
                guard let first = scanner.point(from: origin), let second = scanner.point(from: origin),
                    let end = scanner.point(from: origin)
                else { return path }
                path.addCurve(to: end, control1: first, control2: second)
                control = second
                current = end
            case "S":
                guard let second = scanner.point(from: origin), let end = scanner.point(from: origin) else { return path }
                let first = lastControl.map { CGPoint(x: 2 * current.x - $0.x, y: 2 * current.y - $0.y) } ?? current
                path.addCurve(to: end, control1: first, control2: second)
                control = second
                current = end
            case "A":
                guard let rx = scanner.number(), let ry = scanner.number(), let rotation = scanner.number(),
                    let large = scanner.flag(), let sweep = scanner.flag(), let end = scanner.point(from: origin)
                else { return path }
                addArc(
                    to: path, from: current, to: end, radii: CGSize(width: abs(rx), height: abs(ry)),
                    rotation: rotation * .pi / 180, large: large, sweep: sweep)
                current = end
            case "Z":
                path.closeSubpath()
                current = start
            default:
                return path
            }
            lastControl = control
        }
        return path
    }

    /// Converts an SVG endpoint arc to its center form (SVG 1.1 appendix F.6.5).
    private static func addArc(
        to path: CGMutablePath, from p0: CGPoint, to p1: CGPoint, radii: CGSize,
        rotation: CGFloat, large: Bool, sweep: Bool
    ) {
        guard radii.width > 0, radii.height > 0, p0 != p1 else {
            path.addLine(to: p1)
            return
        }
        let cosR = cos(rotation)
        let sinR = sin(rotation)
        let dx = (p0.x - p1.x) / 2
        let dy = (p0.y - p1.y) / 2
        let x1 = cosR * dx + sinR * dy
        let y1 = -sinR * dx + cosR * dy

        var rx = radii.width
        var ry = radii.height
        let lambda = (x1 * x1) / (rx * rx) + (y1 * y1) / (ry * ry)
        if lambda > 1 {
            rx *= sqrt(lambda)
            ry *= sqrt(lambda)
        }

        let numerator = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1
        let denominator = rx * rx * y1 * y1 + ry * ry * x1 * x1
        let factor = (large == sweep ? -1 : 1) * sqrt(max(0, numerator / denominator))
        let cx1 = factor * rx * y1 / ry
        let cy1 = -factor * ry * x1 / rx
        let center = CGPoint(
            x: cosR * cx1 - sinR * cy1 + (p0.x + p1.x) / 2,
            y: sinR * cx1 + cosR * cy1 + (p0.y + p1.y) / 2)

        let startAngle = atan2((y1 - cy1) / ry, (x1 - cx1) / rx)
        let endAngle = atan2((-y1 - cy1) / ry, (-x1 - cx1) / rx)
        var delta = endAngle - startAngle
        if sweep, delta < 0 {
            delta += 2 * .pi
        } else if !sweep, delta > 0 {
            delta -= 2 * .pi
        }

        let transform = CGAffineTransform(translationX: center.x, y: center.y)
            .rotated(by: rotation)
            .scaledBy(x: rx, y: ry)
        path.addRelativeArc(center: .zero, radius: 1, startAngle: startAngle, delta: delta, transform: transform)
    }

    private struct Scanner {
        private let characters: [Character]
        private var index = 0

        init(_ text: String) {
            characters = Array(text)
        }

        /// Reads a command letter. With none, repeats `previous` when more numbers follow.
        mutating func nextCommand(after previous: Character) -> Character? {
            skipSeparators()
            guard index < characters.count else {
                return nil
            }
            if characters[index].isLetter {
                defer { index += 1 }
                return characters[index]
            }
            return previous.uppercased() == "Z" ? nil : previous
        }

        mutating func point(from origin: CGPoint) -> CGPoint? {
            guard let x = number(), let y = number() else {
                return nil
            }
            return CGPoint(x: origin.x + x, y: origin.y + y)
        }

        /// Arc flags are one digit each and may run into the next number.
        mutating func flag() -> Bool? {
            skipSeparators()
            guard index < characters.count, characters[index] == "0" || characters[index] == "1" else {
                return nil
            }
            defer { index += 1 }
            return characters[index] == "1"
        }

        mutating func number() -> CGFloat? {
            skipSeparators()
            var text = ""
            var seenDot = false
            while index < characters.count {
                let character = characters[index]
                let isSign = (character == "-" || character == "+") && text.isEmpty
                let isDot = character == "." && !seenDot
                guard character.isNumber || isSign || isDot else {
                    break
                }
                seenDot = seenDot || isDot
                text.append(character)
                index += 1
            }
            return Double(text).map { CGFloat($0) }
        }

        private mutating func skipSeparators() {
            while index < characters.count, characters[index] == " " || characters[index] == "," {
                index += 1
            }
        }
    }
}
