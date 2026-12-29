import Cocoa

/// The corners of every card on the desktop.
let cardRadius: CGFloat = 26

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
    var strength: CGFloat = 0.5 {
        didSet {
            blur?.alphaValue = strength
            shade.layer?.backgroundColor = color(0x161b28, strength * 0.25).cgColor
        }
    }

    init(_ strength: CGFloat = 0.5) {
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
