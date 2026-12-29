import Cocoa

/// The corners of every card on the desktop.
let cardRadius: CGFloat = 20
/// The flip cards are drawn larger than they are shown.
let flipRadius: CGFloat = 23

/// What is behind the text of a widget. macOS 26 has Liquid Glass, which bends the wallpaper at its
/// edges. Older systems get the blurred background they had before.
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

    private static let smallest: CGFloat = 70

    private let drop: NSView?
    private let shade = NSView()
    /// Large glass also draws a soft shadow in its corners, which would give the window a square outline.
    private let clip = NSView()
    private let blur: NSVisualEffectView?

    /// The shade keeps white text readable on a bright wallpaper.
    var strength: CGFloat = 0.57 {
        didSet {
            blur?.alphaValue = strength
            // Whole, the glass smears a photo to a murky brown. Partly clear, the photo stays recognizable.
            drop?.alphaValue = 0.5 + 0.26 * strength
            shade.layer?.backgroundColor = color(0x000000, strength * 0.24).cgColor
        }
    }

    init(_ strength: CGFloat = 0.57) {
        drop = Self.kind?.init(frame: .zero)
        blur = drop == nil ? NSVisualEffectView() : nil
        super.init(frame: .zero)
        appearance = NSAppearance(named: .darkAqua)
        if let drop {
            drop.setValue(0, forKey: "style")  // Regular looks the same at every size, clear does not.
            shade.wantsLayer = true
            shade.layer!.cornerCurve = .continuous
            clip.wantsLayer = true
            clip.layer!.cornerCurve = .continuous
            clip.layer!.masksToBounds = true
            addSubview(clip)
            clip.addSubview(drop)
            clip.addSubview(shade)
        }
        if let blur {
            blur.material = .hudWindow
            blur.state = .active
            blur.blendingMode = .behindWindow
            addSubview(blur)
        }
        defer { self.strength = strength }
    }
    required init?(coder: NSCoder) { nil }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    // MARK: Light and pressing

    /// Exists only while the pointer is over the card, so that a widget at rest costs nothing.
    private(set) var light: PointerLight?
    static var calm: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        guard drop != nil else { return }
        addTrackingArea(
            NSTrackingArea(
                rect: clip.frame, options: [.mouseEnteredAndExited, .mouseMoved, .activeAlways], owner: self))
    }
    override func mouseEntered(with event: NSEvent) { shine(clip.convert(event.locationInWindow, from: nil)) }
    override func mouseMoved(with event: NSEvent) { shine(clip.convert(event.locationInWindow, from: nil)) }
    override func mouseExited(with event: NSEvent) { shine(nil) }

    func shine(_ point: NSPoint?) {
        guard let point, !Self.calm else {
            light?.leave()
            light = nil
            return
        }
        if light == nil, let layer = clip.layer {
            light = PointerLight(in: layer, radius: shade.layer?.cornerRadius ?? cardRadius)
        }
        light?.move(to: point)
    }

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
        // macOS turns glass whose shorter side is 64 or less white on a bright wallpaper, and the white text
        // on it cannot be read. A larger piece stays dark, and what is too much of it is cut off.
        let spare = NSSize(
            width: max(0, Self.smallest - card.width) / 2, height: max(0, Self.smallest - card.height) / 2)
        drop?.frame = clip.bounds.insetBy(dx: -spare.width, dy: -spare.height)
        clip.layer?.borderWidth = spare == .zero ? 0 : 0.8
        clip.layer?.borderColor = color(0xffffff, 0.22).cgColor
        blur?.frame = card
        drop?.setValue(round, forKey: "cornerRadius")
        for view in [clip, shade] { view.layer?.cornerRadius = round }
        blur?.maskImage = glassMask(round)
        // The window takes its shadow from what it shows, which has square corners until the glass is there.
        DispatchQueue.main.async { [weak self] in self?.window?.invalidateShadow() }
    }
}

/// Soft light on the glass around the pointer, brighter on the edge that is close to it.
final class PointerLight {
    private let all = CALayer()
    private let glow = CAGradientLayer(), edge = CAGradientLayer()
    private let rim = CALayer()

    init(in card: CALayer, radius: CGFloat) {
        all.frame = card.bounds
        for (layer, reach, alpha) in [(glow, CGFloat(150), CGFloat(0.13)), (edge, 110, 0.8)] {
            layer.type = .radial
            layer.colors = [color(0xffffff, alpha).cgColor, color(0xffffff, 0).cgColor]
            layer.startPoint = P(x: 0.5, y: 0.5)
            layer.endPoint = P(x: 1, y: 1)
            layer.bounds = R(x: 0, y: 0, width: reach * 2, height: reach * 2)
        }
        let ring = CALayer()
        ring.frame = card.bounds
        ring.cornerRadius = radius
        ring.cornerCurve = .continuous
        ring.borderWidth = 1.2
        ring.borderColor = .black
        rim.frame = card.bounds
        rim.mask = ring
        rim.addSublayer(edge)
        all.addSublayer(glow)
        all.addSublayer(rim)
        card.addSublayer(all)
        fade(0, 1, 0.18)
    }

    func move(to point: P) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        glow.position = point
        edge.position = point
        CATransaction.commit()
    }

    func leave() {
        let gone = all
        all.opacity = 0
        CATransaction.begin()
        CATransaction.setCompletionBlock { gone.removeFromSuperlayer() }
        fade(1, 0, 0.25)
        CATransaction.commit()
    }

    private func fade(_ from: Float, _ to: Float, _ time: Double) {
        let change = CABasicAnimation(keyPath: "opacity")
        change.fromValue = from
        change.toValue = to
        change.duration = time
        all.add(change, forKey: "fade")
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
