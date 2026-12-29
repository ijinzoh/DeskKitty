import Cocoa

/// Real Liquid Glass for the pictures of the documentation. Started with --pictures, the checks put the background
/// and the empty cards on the screen for a moment and photograph only these windows of their own.
enum GlassShot {
    static let wanted = CommandLine.arguments.contains("--pictures") && CardGlass.liquid
    private static var cards: [(R, CGFloat, Bool)]?
    /// For a card without small text, except for the clock, which is known by its corners.
    static var large = false

    /// Called for every card of a picture. Returns true when the card is already in the background.
    static func covers(_ rect: R, _ radius: CGFloat) -> Bool {
        guard cards != nil, let ctx = NSGraphicsContext.current?.cgContext else { return false }
        let real = ctx.convertToDeviceSpace(rect)
        let k = ctx.convertToDeviceSpace(CGSize(width: 1, height: 0)).width / scale
        cards!.append(
            (
                R(
                    x: real.minX / scale, y: (CGFloat(ctx.height) - real.maxY) / scale,
                    width: real.width / scale,
                    height: real.height / scale), radius * k,
                !large && radius != flipRadius
            ))
        return true
    }
    private static let scale: CGFloat = 3

    static func picture(_ size: NSSize, ground: () -> Void, draw: () -> Void) -> CGImage {
        guard wanted else {
            return bitmap(size) {
                ground()
                draw()
            }
        }
        cards = []
        defer { cards = nil }
        _ = bitmap(size, draw)
        let back = take(bitmap(size, ground), size, cards!)
        return bitmap(size) {
            NSGraphicsContext.current!.cgContext.draw(back, in: R(origin: .zero, size: size))
            draw()
        }
    }

    private static func take(_ ground: CGImage, _ size: NSSize, _ cards: [(R, CGFloat, Bool)]) -> CGImage {
        let screen = NSScreen.screens[0].frame
        let place = R(x: screen.minX + 60, y: screen.minY + 60, width: size.width, height: size.height)
        func window(_ frame: R, _ view: NSView, _ level: Int) -> NSPanel {
            let panel = NSPanel(
                contentRect: frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered,
                defer: false)
            panel.isReleasedWhenClosed = false
            panel.isOpaque = false
            panel.backgroundColor = .clear
            panel.level = NSWindow.Level(rawValue: level)
            panel.contentView!.addSubview(view)
            return panel
        }
        let picture = NSImageView(frame: R(origin: .zero, size: size))
        picture.imageScaling = .scaleAxesIndependently
        picture.image = NSImage(cgImage: ground, size: size)
        var all = [window(place, picture, 3)]
        Wallpaper.shown = Wallpaper.shrink(ground).map { ($0, place) }
        defer { Wallpaper.shown = nil }
        for (rect, radius, small) in cards {
            let glass = CardGlass(0.62, small: small)
            let panel = window(rect.offsetBy(dx: place.minX, dy: place.minY), glass, 4)
            glass.shape(R(origin: .zero, size: rect.size), radius: radius)
            panel.hasShadow = true
            all.append(panel)
        }
        for panel in all { panel.orderFrontRegardless() }
        RunLoop.main.run(until: Date(timeIntervalSinceNow: 0.8))
        defer { for panel in all { panel.orderOut(nil) } }
        typealias Take = @convention(c) (CGRect, CFArray, UInt32) -> Unmanaged<CGImage>?
        let take = unsafeBitCast(
            dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGWindowListCreateImageFromArray")!, to: Take.self
        )
        var ids = all.reversed().map { UnsafeRawPointer(bitPattern: UInt($0.windowNumber)) }
        let list = CFArrayCreate(nil, &ids, ids.count, nil)!
        let area = CGRect(
            x: place.minX, y: screen.maxY - place.maxY, width: size.width, height: size.height)
        return take(area, list, 0)!.takeRetainedValue()
    }

    /// Hills, because a plain gradient does not show what glass does.
    static func hills(_ colors: [Int], in area: R) {
        NSGradient(colors: colors.map { color($0) })!.draw(in: area, angle: 28)
        for (level, bend, alpha, tint) in [
            (0.62, 0.2, 0.55, colors[1]), (0.34, -0.24, 0.6, colors[2]), (0.1, 0.16, 0.75, colors[0]),
        ] {
            let path = NSBezierPath()
            let y = area.height * level
            let d = area.height * bend
            let w = area.width
            path.move(to: P(x: 0, y: y))
            path.curve(
                to: P(x: w * 0.52, y: y - d * 0.3), controlPoint1: P(x: w * 0.18, y: y + d * 1.5),
                controlPoint2: P(x: w * 0.36, y: y - d * 1.4))
            path.curve(
                to: P(x: w, y: y + d * 0.7), controlPoint1: P(x: w * 0.68, y: y + d),
                controlPoint2: P(x: w * 0.85, y: y - d * 0.5))
            path.line(to: P(x: w, y: 0))
            path.line(to: .zero)
            path.close()
            color(tint, alpha).setFill()
            path.fill()
        }
    }
}
