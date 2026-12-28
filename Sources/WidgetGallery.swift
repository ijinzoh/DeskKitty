import Cocoa

/// The widgets that are not on the desktop, each with a picture. It exists only while it is open.
final class WidgetGallery: NSPanel {
    static let card = NSSize(width: 208, height: 154)
    private static let gap: CGFloat = 12
    private static let edge: CGFloat = 18
    private static let head: CGFloat = 34
    private let add: (Piece) -> Void
    private var pictures = [Piece: NSImage]()
    private(set) var cards = [GalleryCard]()

    init(level: NSWindow.Level, add: @escaping (Piece) -> Void) {
        self.add = add
        super.init(
            contentRect: R(x: 0, y: 0, width: 320, height: 200),
            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        title = "위젯 추가"
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        isOpaque = false
        backgroundColor = .clear
        hasShadow = true
        self.level = level
        collectionBehavior = [.canJoinAllSpaces, .ignoresCycle]
        appearance = NSAppearance(named: .darkAqua)
        let base = NSVisualEffectView(frame: contentLayoutRect)
        base.material = .hudWindow
        base.state = .active
        base.maskImage = glassMask(22)
        contentView = base
    }

    /// Fill the panel and place it over the editing bar, or under it when the bar was dragged up.
    func show(_ keys: [Piece], several: Bool, beside bar: R, within area: R) {
        let step = NSSize(width: Self.card.width + Self.gap, height: Self.card.height + Self.gap)
        let room = max(1, Int((area.width - 32 - 2 * Self.edge + Self.gap) / step.width))
        let columns = min(room, keys.count, keys.count > 8 ? 5 : 4)
        let rows = (keys.count + columns - 1) / columns
        let size = NSSize(
            width: CGFloat(columns) * step.width - Self.gap + 2 * Self.edge,
            height: CGFloat(rows) * step.height - Self.gap + 2 * Self.edge + Self.head)
        var origin = P(x: round(bar.midX - size.width / 2), y: bar.maxY + 10)
        if origin.y + size.height > area.maxY - 8 { origin.y = bar.minY - 10 - size.height }
        origin.x = min(max(origin.x, area.minX + 8), area.maxX - 8 - size.width)
        origin.y = min(max(origin.y, area.minY + 8), area.maxY - 8 - size.height)
        setFrame(R(origin: origin, size: size), display: true)

        let base = contentView!
        let old = base.subviews
        for view in old { view.removeFromSuperview() }
        // One of them is still handling the click that added a widget.
        DispatchQueue.main.async { withExtendedLifetime(old) {} }
        let label = NSTextField(labelWithString: "위젯 추가")
        label.font = .systemFont(ofSize: 14, weight: .semibold)
        label.textColor = .white
        label.frame = R(
            x: Self.edge, y: size.height - Self.edge - 16, width: size.width - 2 * Self.edge, height: 20)
        base.addSubview(label)
        cards = keys.enumerated().map { i, key in
            let picture = pictures[key] ?? WidgetPreview.image(key, size: GalleryCard.picture)
            pictures[key] = picture
            let name = key.isTerminal && several ? "새 터미널 창" : key.label
            let card = GalleryCard(key, name, picture)
            card.frame = R(
                origin: P(
                    x: Self.edge + CGFloat(i % columns) * step.width,
                    y: size.height - Self.edge - Self.head - CGFloat(i / columns) * step.height
                        - Self.card.height),
                size: Self.card)
            card.target = self
            card.action = #selector(choose(_:))
            base.addSubview(card)
            return card
        }
        invalidateShadow()
    }

    @objc private func choose(_ card: GalleryCard) { add(card.key) }
}

final class GalleryCard: NSButton {
    static let picture = NSSize(width: 184, height: 106)
    let key: Piece
    private let name: String
    private let preview: NSImage
    private var hover = false

    init(_ key: Piece, _ name: String, _ preview: NSImage) {
        self.key = key
        self.name = name
        self.preview = preview
        super.init(frame: R(origin: .zero, size: WidgetGallery.card))
        title = ""
        isBordered = false
        toolTip = name + " 추가"
        setAccessibilityLabel(name + " 추가")
        addTrackingArea(
            NSTrackingArea(
                rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }
    required init?(coder: NSCoder) { fatalError() }

    override var isFlipped: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .pointingHand) }
    override func mouseEntered(with event: NSEvent) {
        hover = true
        needsDisplay = true
    }
    override func mouseExited(with event: NSEvent) {
        hover = false
        needsDisplay = true
    }

    override func draw(_ rect: R) {
        let strength = isHighlighted ? 0.24 : (hover ? 0.17 : 0.08)
        pill(
            bounds.insetBy(dx: 0.5, dy: 0.5), 16, color(0xffffff, strength),
            color(0xffffff, hover ? 0.42 : 0.16), 0.8)
        let size = Self.picture
        preview.draw(
            in: R(
                x: (bounds.width - size.width) / 2, y: bounds.maxY - 10 - size.height, width: size.width,
                height: size.height))
        caption(name, x: bounds.midX, y: 19, size: 12.5, center: true)
        let spot = R(x: bounds.maxX - 28, y: 9, width: 19, height: 19)
        pill(spot, 9.5, color(0x34c759))
        pill(R(x: spot.midX - 4.5, y: spot.midY - 0.9, width: 9, height: 1.8), 0.9, .white)
        pill(R(x: spot.midX - 0.9, y: spot.midY - 4.5, width: 1.8, height: 9), 0.9, .white)
    }
}

extension Piece {
    /// One of each, in the order of the menu.
    static let kinds: [Piece] = [
        .clock, .weather, .calendar, .reminders, .garden, .monitor, .terminal, .focus, .today, .shelf,
    ]
    /// The setting that shows this widget. All terminals share one.
    var switchKey: String {
        switch self {
        case .clock: return "clock"
        case .weather, .calendar, .reminders: return cardKeys[rawValue - 1]
        case .shelf: return "shelf"
        case .garden: return "gardenOn"
        case .monitor: return "monitorOn"
        case .focus: return "focusOn"
        case .today: return "todayOn"
        case .terminal, .terminal2, .terminal3, .terminal4: return "terminalOn"
        }
    }
}
