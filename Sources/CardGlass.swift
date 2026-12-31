import Cocoa

/// The corners of every card on the desktop.
let cardRadius: CGFloat = 20
/// The flip cards are drawn larger than they are shown.
let flipRadius: CGFloat = 23

/// What is behind the text of a widget. macOS 26 has Liquid Glass, which bends the wallpaper at its
/// edges. Older systems get the blurred background they had before.
///
/// The model is the Control Center. The two public styles of glass smear a photo behind cards of this size to
/// a murky brown. The sharp glass of the system has no public name. Without it, the middle of the clear glass
/// is mostly left out.
final class CardGlass: NSView {
    /// Found by name, so that the app can still be built for and with older systems.
    private static let kind: NSView.Type? = {
        guard #available(macOS 26, *), let type = NSClassFromString("NSGlassEffectView") as? NSView.Type,
            ["setCornerRadius:", "setStyle:"].allSatisfy({
                type.instancesRespond(to: NSSelectorFromString($0))
            })
        else { return nil }
        return type
    }()
    static var liquid: Bool { kind != nil }

    private static let sharpen = NSSelectorFromString("set_variant:")
    /// Whether this macOS has the glass that stays sharp and bends only at its edge.
    static let sharp = kind?.instancesRespond(to: sharpen) ?? false

    private static let smallest: CGFloat = 70
    /// How much of the edge of the sharp glass is cut off. It bends the wallpaper far more than the Control Center.
    private static let trimmed: CGFloat = 8

    private let drop: NSView?
    private let shade = NSView()
    /// Large glass also draws a soft shadow in its corners, which would give the window a square outline.
    private let clip = NSView()
    private let blur: NSVisualEffectView?
    private let rim = CAGradientLayer(), ring = CAShapeLayer()
    /// The narrow shade inside the rim, which makes the glass look thick.
    private let depth = CAShapeLayer()

    /// The shade keeps white text readable on a bright wallpaper.
    var strength: CGFloat = 0.57 {
        didSet { tint() }
    }
    /// Whether the card lies on the wallpaper, and not on other windows.
    var grounded = true

    /// Dark enough for white text, and no darker than that.
    static func cover(_ light: CGFloat?, _ strength: CGFloat) -> CGFloat {
        let need = light.map { min(0.36, max(0.08, 1 - 0.66 / max(0.01, $0))) } ?? 0.2
        return min(0.75, need * strength / 0.57)
    }

    #if DESKKITTY_TESTS
        /// Stands in for the setting of the Mac, which the checks must not change.
        static var askedContrast: Bool?
        var density: CGFloat { blur?.alphaValue ?? shade.layer?.backgroundColor?.alpha ?? 0 }
    #endif
    /// Whether "Increase contrast" is on in the accessibility settings of macOS.
    static var contrast: Bool {
        #if DESKKITTY_TESTS
            if let askedContrast { return askedContrast }
        #endif
        return NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
    }

    /// With increased contrast, white text reaches 4.5 : 1 even on the brightest spot of the card. A wallpaper
    /// that is not known counts as white.
    static func firmCover(_ peak: CGFloat?) -> CGFloat { max(0, 1 - 0.46 / max(0.01, peak ?? 1)) }

    private func tint() {
        var alpha = strength * 0.5
        let area = window.map { $0.convertToScreen(convert(clip.frame, to: nil)) }
        if Self.sharp {
            alpha = grounded ? Self.cover(area.flatMap { Wallpaper.light($0) }, strength) : 0.17
        }
        if Self.contrast, grounded {
            alpha = max(alpha, Self.firmCover(area.flatMap { Wallpaper.light($0, peak: true) }))
        }
        blur?.alphaValue = Self.contrast ? 1 : strength
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        shade.layer?.backgroundColor = color(0x000000, alpha).cgColor
        CATransaction.commit()
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        let center = NotificationCenter.default
        center.removeObserver(self)
        let system = NSWorkspace.shared.notificationCenter
        system.removeObserver(self)
        if window != nil {
            system.addObserver(
                self, selector: #selector(moved),
                name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        }
        guard Self.sharp, grounded, let window else { return }
        center.addObserver(
            self, selector: #selector(moved), name: NSWindow.didMoveNotification, object: window)
        center.addObserver(self, selector: #selector(moved), name: Wallpaper.changed, object: nil)
        tint()
    }
    @objc private func moved() { tint() }

    /// - Parameter strength: How dense the background of older systems is. Liquid Glass is the same everywhere.
    init(_ strength: CGFloat = 0.57) {
        drop = Self.kind?.init(frame: .zero)
        blur = drop == nil ? NSVisualEffectView() : nil
        super.init(frame: .zero)
        appearance = NSAppearance(named: .darkAqua)
        if let drop {
            if Self.sharp, let method = drop.method(for: Self.sharpen) {
                typealias Choose = @convention(c) (NSView, Selector, Int) -> Void
                unsafeBitCast(method, to: Choose.self)(drop, Self.sharpen, 11)
            } else {
                drop.setValue(1, forKey: "style")  // Clear, and not the darker regular glass.
            }
            drop.wantsLayer = true
            shade.wantsLayer = true
            shade.layer!.cornerCurve = .continuous
            clip.wantsLayer = true
            clip.layer!.cornerCurve = .continuous
            clip.layer!.masksToBounds = true
            addSubview(clip)
            clip.addSubview(drop)
            clip.addSubview(shade)
            // Light from above, which also leaves at the bottom.
            let light = Self.sharp ? [0.68, 0.36, 0.32, 0.6] : [0.8, 0.36, 0.28, 0.64]
            rim.colors = light.map { color(0xffffff, $0).cgColor }
            rim.locations = [0, 0.35, 0.65, 1]
            rim.startPoint = P(x: 0.3, y: 1)
            rim.endPoint = P(x: 0.7, y: 0)
            rim.zPosition = 1
            rim.mask = ring
            ring.fillColor = nil
            ring.strokeColor = .black
            ring.lineWidth = Self.sharp ? 0.75 : 1.1
            clip.layer!.addSublayer(rim)
            if Self.sharp {
                // It lies around the card. Only its shadow reaches inside.
                depth.fillRule = .evenOdd
                depth.fillColor = .black
                depth.shadowOpacity = 0.75
                depth.shadowRadius = 3
                depth.shadowOffset = .zero
                depth.zPosition = 0.5
                clip.layer!.addSublayer(depth)
            }
        }
        if let blur {
            blur.material = .hudWindow
            blur.state = .active
            blur.blendingMode = .behindWindow
            addSubview(blur)
        }
        defer { self.strength = drop == nil ? strength : 0.57 }
    }
    required init?(coder: NSCoder) { nil }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    private static var edges = [CGFloat: CGImage]()

    /// A mask that stretches: whole at the edge, where the glass bends the wallpaper, and mostly open inside.
    private static func edge(_ round: CGFloat) -> CGImage? {
        if let known = edges[round] { return known }
        let band: CGFloat = 18
        let middle: CGFloat = 0.35
        let half = ceil(max(round, band)) + 2
        let side = Int(half) * 4
        guard
            let context = CGContext(
                data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: side * 4,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        let bytes = context.data!.bindMemory(to: UInt8.self, capacity: side * side * 4)
        for y in 0..<side {
            for x in 0..<side {
                let dx = abs((CGFloat(x) + 0.5) / 2 - half) - half + round
                let dy = abs((CGFloat(y) + 0.5) / 2 - half) - half + round
                let deep = round - min(max(dx, dy), 0) - hypot(max(dx, 0), max(dy, 0))
                let t = min(1, max(0, deep / band))
                let alpha = UInt8(255 * (1 - (1 - middle) * t * t * (3 - 2 * t)))
                for i in 0..<4 { bytes[(y * side + x) * 4 + i] = alpha }
            }
        }
        edges[round] = context.makeImage()
        return edges[round]
    }

    /// A soft shadow keeps what is written on clear glass readable on a bright wallpaper.
    static func lift(_ view: NSView) {
        guard liquid else { return }
        view.wantsLayer = true
        view.layer!.masksToBounds = false
        let shadow = NSShadow()
        shadow.shadowColor = color(0x000000, 0.55)
        shadow.shadowBlurRadius = 3
        shadow.shadowOffset = NSSize(width: 0, height: -0.5)
        view.shadow = shadow
    }

    // MARK: Pressing

    static var calm: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

    /// The card gives way under a click and springs back.
    static func press(_ window: NSWindow?, _ down: Bool) {
        guard !calm, let base = window?.contentView, let layer = base.layer else { return }
        let size = base.bounds.size
        let k: CGFloat = down ? 0.965 : 1
        var turn = CATransform3DMakeScale(k, k, 1)
        turn.m41 = size.width * (1 - k) * (0.5 - layer.anchorPoint.x)
        turn.m42 = size.height * (1 - k) * (0.5 - layer.anchorPoint.y)
        guard !CATransform3DEqualToTransform(turn, layer.sublayerTransform) else { return }
        let spring = CASpringAnimation(keyPath: "sublayerTransform")
        spring.stiffness = down ? 900 : 420
        spring.damping = down ? 50 : 15
        spring.fromValue = (layer.presentation() ?? layer).sublayerTransform
        spring.toValue = turn
        spring.duration = spring.settlingDuration
        layer.add(spring, forKey: "press")
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layer.sublayerTransform = turn
        CATransaction.commit()
    }

    /// - Parameter margin: The space around the card that is left for the shadow of its window.
    func shape(_ frame: R, radius: CGFloat = cardRadius, margin: NSSize = .zero) {
        self.frame = frame
        let card = bounds.insetBy(dx: margin.width, dy: margin.height)
        let round = min(radius, card.height / 2, card.width / 2)
        clip.frame = card
        shade.frame = clip.bounds
        // macOS turns clear glass whose shorter side is 64 or less white on a bright wallpaper, and the white
        // text on it cannot be read. A larger piece stays dark, and what is too much of it is cut off.
        var spare = NSSize(
            width: max(0, Self.smallest - card.width) / 2, height: max(0, Self.smallest - card.height) / 2)
        if Self.sharp { spare = NSSize(width: Self.trimmed, height: Self.trimmed) }
        drop?.frame = clip.bounds.insetBy(dx: -spare.width, dy: -spare.height)
        blur?.frame = card
        drop?.setValue(Self.sharp ? round + Self.trimmed : round, forKey: "cornerRadius")
        for view in [clip, shade] { view.layer?.cornerRadius = round }
        if let drop {
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            rim.frame = clip.bounds
            ring.frame = clip.bounds
            let half = ring.lineWidth / 2
            let line = clip.bounds.insetBy(dx: half, dy: half)
            let bend = max(0, min(round, line.width / 2, line.height / 2) - half)
            ring.path = CGPath(roundedRect: line, cornerWidth: bend, cornerHeight: bend, transform: nil)
            if Self.sharp {
                let around = CGMutablePath()
                around.addRect(clip.bounds.insetBy(dx: -20, dy: -20))
                around.addRoundedRect(in: clip.bounds, cornerWidth: round, cornerHeight: round)
                depth.path = around
            } else {
                let hole = drop.layer?.mask ?? CALayer()
                hole.contents = Self.edge(round)
                hole.contentsScale = 2
                hole.contentsCenter = R(x: 0.5, y: 0.5, width: 0.0001, height: 0.0001)
                hole.frame = clip.bounds.offsetBy(dx: -drop.frame.minX, dy: -drop.frame.minY)
                drop.layer?.mask = hole
            }
            CATransaction.commit()
        }
        blur?.maskImage = glassMask(round)
        tint()
        // The window takes its shadow from what it shows, which has square corners until the glass is there.
        DispatchQueue.main.async { [weak self] in self?.window?.invalidateShadow() }
    }
}

/// The light on a card and its edge. Liquid Glass brings its own.
func paintCard(_ rect: R, radius: CGFloat = cardRadius, scale: CGFloat = 1, light: C, dark: C, angle: CGFloat)
{
    guard !CardGlass.liquid else { return }
    let path = NSBezierPath(
        roundedRect: rect.insetBy(dx: 0.5 / scale, dy: 0.5 / scale), xRadius: radius / scale,
        yRadius: radius / scale)
    NSGradient(starting: light, ending: dark)!.draw(in: path, angle: angle)
    color(0xffffff, 0.27).setStroke()
    path.lineWidth = 0.8 / scale
    path.stroke()
}
