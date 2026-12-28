import Cocoa

/// A desktop panel with the shared glass background. The card draws inside an
/// 8 × 4 point margin that is left for the window shadow.
class GlassWidget<Card: NSView> {
    let view: Card
    let panel: NSPanel
    private let glass = NSVisualEffectView()

    init(_ view: Card, title: String, on custom: NSPanel? = nil) {
        self.view = view
        panel =
            custom
            ?? NSPanel(
                contentRect: view.bounds, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered,
                defer: false)
        panel.title = title
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        panel.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
        glass.material = .hudWindow
        glass.appearance = NSAppearance(named: .darkAqua)
        glass.state = .active
        glass.blendingMode = .behindWindow
        glass.alphaValue = 0.57
        panel.contentView!.addSubview(glass)
        panel.contentView!.addSubview(view)
        resize(view.frame.size, force: true)
    }

    func resize(_ size: NSSize, force: Bool = false) {
        guard force || view.frame.size != size else { return }
        panel.setContentSize(size)
        view.frame = NSRect(origin: .zero, size: size)
        glass.frame = view.frame
        glass.maskImage = glassMask(17, dx: 8, dy: 4)
        view.needsLayout = true
        view.needsDisplay = true
        panel.invalidateShadow()
        panel.invalidateCursorRects(for: view)
    }

    func show(_ visible: Bool) {
        if visible { panel.orderFrontRegardless() } else { panel.orderOut(nil) }
    }
}

/// A rounded mask that stretches, so that large glass does not need a picture of its own size.
func glassMask(_ radius: CGFloat, dx: CGFloat = 0, dy: CGFloat = 0) -> NSImage {
    let side = ceil(radius)
    let size = NSSize(width: 2 * (side + dx) + 2, height: 2 * (side + dy) + 2)
    let mask = NSImage(size: size, flipped: false) { r in
        pill(r.insetBy(dx: dx, dy: dy), radius, .black)
        return true
    }
    mask.capInsets = NSEdgeInsets(top: side + dy, left: side + dx, bottom: side + dy, right: side + dx)
    mask.resizingMode = .stretch
    return mask
}
