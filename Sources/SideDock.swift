import Cocoa

/// The apps between Finder and Downloads. Both ends stay where they are when an app disappears.
enum DockApps {
    static let limit = 10
    static let finder = URL(fileURLWithPath: "/System/Library/CoreServices/Finder.app")
    static var downloads: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads")
    }

    /// Everything that was chosen, also an app that is missing for the moment.
    private static var stored: [String] {
        prefs.stringArray(forKey: "dockApps")
            ?? ["/Applications/Safari.app"]
            + ["Notes", "Calendar", "Reminders"].map { "/System/Applications/" + $0 + ".app" }
    }

    static var shown: [String] {
        var paths = [String]()
        for path in stored where paths.count < limit {
            guard isApp(path), path != finder.path, !paths.contains(path) else { continue }
            paths.append(path)
        }
        return paths
    }

    static func isApp(_ path: String) -> Bool {
        (path as NSString).pathExtension == "app" && FileManager.default.fileExists(atPath: path)
    }

    /// Finder and the settings can name the same app by two paths, for example Safari.
    static func fresh(_ paths: [String]) -> [String] {
        func id(_ path: String) -> String { Bundle(path: path)?.bundleIdentifier ?? path }
        var known = Set((shown + [finder.path]).map(id))
        return paths.filter { isApp($0) && known.insert(id($0)).inserted }
    }

    /// Puts apps in front of the one that has this place now, or behind all others.
    static func insert(_ paths: [String], at place: Int) {
        let others = shown.filter { !paths.contains($0) }
        var list = stored.filter { !paths.contains($0) }
        let next = place < others.count ? list.firstIndex(of: others[place]) : nil
        list.insert(contentsOf: paths, at: next ?? list.count)
        prefs.set(list, forKey: "dockApps")
    }

    static func remove(_ path: String) {
        prefs.set(stored.filter { $0 != path }, forKey: "dockApps")
    }
}

/// Places from the top. With many apps on a small screen the icons get smaller instead of leaving it.
struct DockShape {
    static let width: CGFloat = 68
    let count: Int
    let pitch: CGFloat
    init(_ count: Int, room: CGFloat = .infinity) {
        self.count = count
        pitch = min(52, floor((room - 24) / CGFloat(count)))
    }
    var height: CGFloat { pitch * CGFloat(count) + 24 }
    func icon(_ i: Int) -> R {
        let size = pitch - 6
        return R(
            x: (Self.width - size) / 2, y: 10 + CGFloat(i) * pitch + (i == count - 1 ? 10 : 0), width: size,
            height: size)
    }
    /// Which app moves down when something is dropped here. Only the pointer counts, so nothing flickers.
    func place(_ y: CGFloat) -> Int {
        min(count - 2, max(0, Int(((y - 7) / pitch).rounded()) - 1))
    }
}

private final class DockRoot: NSView {
    weak var dock: SideDock?
    override var isFlipped: Bool { true }
    override func draggingEntered(_ info: NSDraggingInfo) -> NSDragOperation { dock?.hold(info) ?? [] }
    override func draggingUpdated(_ info: NSDraggingInfo) -> NSDragOperation { dock?.hold(info) ?? [] }
    override func draggingExited(_ info: NSDraggingInfo?) { dock?.leave() }
    override func draggingEnded(_ info: NSDraggingInfo) { dock?.leave() }
    override func performDragOperation(_ info: NSDraggingInfo) -> Bool { dock?.drop(info) ?? false }
}

private final class DockGlass: NSView {
    private let card = CardGlass(1, small: false)
    override var isFlipped: Bool { true }
    init() {
        super.init(frame: .zero)
        card.grounded = false
        addSubview(card)
    }
    required init?(coder: NSCoder) { nil }
    override func setFrameSize(_ size: NSSize) {
        super.setFrameSize(size)
        card.shape(bounds)
    }
}

final class QuickButton: NSButton {
    weak var dock: SideDock?
    var path = ""
    /// Where the icon is on its way to.
    var goal = R.zero
    var leaving = false
    var movable = false
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .pointingHand) }
    override func mouseDown(with event: NSEvent) {
        if event.modifierFlags.contains(.control), let menu {
            NSMenu.popUpContextMenu(menu, with: event, for: self)
            return
        }
        highlight(true)
        defer { highlight(false) }
        while let next = window?.nextEvent(matching: [.leftMouseUp, .leftMouseDragged]) {
            let a = event.locationInWindow
            let b = next.locationInWindow
            if next.type == .leftMouseUp {
                if bounds.contains(convert(b, from: nil)) { sendAction(action, to: target) }
                return
            }
            if movable && hypot(a.x - b.x, a.y - b.y) > 4 {
                dock?.lift(self, event)
                return
            }
        }
    }
}

/// A few words next to the pointer, or an icon that goes away. Clicks pass through it.
private final class DockNote {
    private let panel = NSPanel(
        contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
    init() {
        panel.level = .popUpMenu
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
    }
    var isVisible: Bool { panel.isVisible }

    func say(_ text: String, near point: P, above: Bool) {
        let label = NSTextField(labelWithString: text)
        label.font = .systemFont(ofSize: 13, weight: .medium)
        label.textColor = .white
        label.sizeToFit()
        let size = NSSize(width: ceil(label.frame.width) + 24, height: 28)
        let back = NSView(frame: R(origin: .zero, size: size))
        back.wantsLayer = true
        back.layer!.backgroundColor = color(0x1d1d1f, 0.88).cgColor
        back.layer!.cornerRadius = 14
        label.frame.origin = P(x: 12, y: floor((28 - label.frame.height) / 2))
        back.addSubview(label)
        panel.contentView = back
        panel.alphaValue = 1
        let origin = above ? P(x: point.x - size.width / 2, y: point.y + 34) : P(x: point.x, y: point.y - 14)
        panel.setFrame(R(origin: origin, size: size), display: true)
        panel.orderFrontRegardless()
    }

    func vanish(_ image: NSImage, at point: P, size: CGFloat) {
        let view = NSImageView(image: image)
        view.imageScaling = .scaleProportionallyUpOrDown
        panel.contentView = view
        panel.alphaValue = 1
        let from = R(x: point.x - size / 2, y: point.y - size / 2, width: size, height: size)
        panel.setFrame(from, display: true)
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup {
            $0.duration = 0.22
            $0.timingFunction = CAMediaTimingFunction(name: .easeIn)
            panel.animator().setFrame(from.insetBy(dx: size * 0.3, dy: size * 0.3), display: true)
            panel.animator().alphaValue = 0
        } completionHandler: { [weak self] in
            self?.hide()
        }
    }

    func hide() { if panel.isVisible { panel.orderOut(nil) } }
}

/// Apps are dragged in, along the Dock and out of it, as in the Dock of macOS.
final class SideDock: NSObject, NSDraggingSource, NSMenuDelegate {
    private static let own = NSPasteboard.PasteboardType("org.deskkitty.dock-app")
    let panel = NSPanel(
        contentRect: R(x: 0, y: 0, width: DockShape.width, height: 100),
        styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private let root = DockRoot()
    private let glass = DockGlass()
    private let line = NSBox()
    private let note = DockNote()
    /// From Finder to Downloads, without icons that are leaving.
    private(set) var buttons = [QuickButton]()
    private var icons = [QuickButton]()
    var addApps: (() -> Void)?
    /// Off when macOS is asked to reduce motion.
    private var moves: Bool {
        (!testing || slow) && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    }
    /// Lets the checks look at every step.
    var slow = false

    /// In a game the pointer is often at the edge. Whoever wants the Dock there can allow it.
    var blocked: (NSScreen) -> Bool = {
        !testing && !prefs.bool(forKey: "dockFullScreen") && FullScreen.on($0)
    }
    var start: TimeInterval?
    var until = 0.0
    var screenFrame = R.zero
    var hover: Int?
    private var safe = R(x: 0, y: 0, width: 1000, height: 10_000)
    private var middle: CGFloat = 0
    private var menuOpen = false

    /// Where the icons make room, and for how many.
    private(set) var gap: (place: Int, size: Int)?
    /// The icon that is dragged, and where it came from.
    private(set) var lifted: String?
    private var home = 0
    private var incoming = (sequence: Int.min, paths: [String]())

    /// Where the Dock is on the screen, and where it is on its way to.
    private var area = R.zero
    private var goal = R.zero
    private var clock: Timer?
    private var last = 0.0

    override init() {
        super.init()
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle, .stationary]
        root.dock = self
        root.registerForDraggedTypes([.fileURL, Self.own])
        glass.appearance = NSAppearance(named: .darkAqua)
        line.boxType = .separator
        glass.addSubview(line)
        root.addSubview(glass)
        panel.contentView = root
        reload()
    }

    // MARK: Icons

    var height: CGFloat { DockShape(buttons.count, room: safe.height - 16).height }
    func frame(_ index: Int, _ active: Bool) -> R {
        let r = DockShape(buttons.count, room: safe.height - 16).icon(index)
        return active ? r.insetBy(dx: -4, dy: -4) : r
    }

    /// Reads the chosen apps again. Icons that stay keep their place and move from there.
    func reload(landed: [String] = []) {
        let paths = [DockApps.finder.path] + DockApps.shown + [DockApps.downloads.path]
        let old = buttons
        buttons = paths.map { path in old.first { $0.path == path } ?? button(path) }
        let added = buttons.filter { !old.contains($0) }
        for b in old where !buttons.contains(b) { b.leaving = true }
        icons = buttons + icons.filter { $0.leaving }
        for (i, b) in buttons.enumerated() { b.tag = i }
        hover = nil
        layout()
        // A dropped icon is already where the pointer left it. Others grow out of their place.
        for b in added {
            b.frame =
                landed.contains(b.path)
                ? b.goal : b.goal.insetBy(dx: b.goal.width / 2 - 1, dy: b.goal.height / 2 - 1)
        }
        if !moves || !panel.isVisible { settle() }
    }

    private func button(_ path: String) -> QuickButton {
        let b = QuickButton(frame: .zero)
        let name =
            path == DockApps.downloads.path
            ? "다운로드" : ((path as NSString).lastPathComponent as NSString).deletingPathExtension
        b.dock = self
        b.path = path
        b.movable = path != DockApps.finder.path && path != DockApps.downloads.path
        b.isBordered = false
        b.title = ""
        b.imagePosition = .imageOnly
        b.image = NSWorkspace.shared.icon(forFile: path)
        b.imageScaling = .scaleProportionallyUpOrDown
        b.toolTip = name
        b.setAccessibilityLabel(name)
        b.target = self
        b.action = #selector(openItem(_:))
        let menu = NSMenu()
        menu.delegate = self
        menu.addItem(Choice("열기", false) { [weak self, weak b] in if let b { self?.openItem(b) } })
        if b.movable {
            menu.addItem(
                Choice("보조 Dock에서 제거", false) { [weak self] in
                    DockApps.remove(path)
                    self?.reload()
                })
        }
        menu.addItem(.separator())
        menu.addItem(Choice("앱 추가…", false) { [weak self] in self?.addApps?() })
        b.menu = menu
        glass.addSubview(b)
        return b
    }

    func menuWillOpen(_ menu: NSMenu) { menuOpen = true }
    func menuDidClose(_ menu: NSMenu) { menuOpen = false }

    @objc func openItem(_ sender: QuickButton) {
        hide()
        let finder = sender.path == DockApps.finder.path
        let url =
            finder ? FileManager.default.homeDirectoryForCurrentUser : URL(fileURLWithPath: sender.path)
        if !NSWorkspace.shared.open(url) { NSSound.beep() }
    }

    // MARK: Motion

    /// The Dock grows to both sides, so the room opens right under the pointer.
    private func place(_ count: Int) -> (R, DockShape) {
        let shape = DockShape(count, room: safe.height - 16)
        let y = min(safe.maxY - shape.height - 8, max(safe.minY + 8, middle - shape.height / 2))
        return (R(x: area.minX, y: y.rounded(), width: DockShape.width, height: shape.height), shape)
    }

    private func layout() {
        let present = buttons.filter { $0.path != lifted }
        let (rect, shape) = place(present.count + (gap?.size ?? 0))
        goal = rect
        for (i, b) in present.enumerated() {
            let moved = i > 0 && i > (gap?.place ?? .max) ? gap!.size : 0
            b.goal = shape.icon(i == present.count - 1 ? shape.count - 1 : i + moved)
            if hover == b.tag { b.goal = b.goal.insetBy(dx: -4, dy: -4) }
        }
        for b in icons {
            b.isHidden = b.path == lifted
            if b.leaving && b.goal.width > 2 {
                b.goal = b.frame.insetBy(dx: b.frame.width / 2 - 1, dy: b.frame.height / 2 - 1)
            }
        }
        guard moves, panel.isVisible else {
            settle()
            return
        }
        // The window has room for both sizes at once. Only what is in it moves.
        panel.setFrame(area.union(goal), display: false)
        put()
        guard clock == nil else { return }
        last = ProcessInfo.processInfo.systemUptime
        let timer = Timer(timeInterval: 1 / 120, repeats: true) { [weak self] _ in
            guard let self else { return }
            let now = ProcessInfo.processInfo.systemUptime
            self.step(now - self.last)
            self.last = now
        }
        RunLoop.main.add(timer, forMode: .common)
        clock = timer
    }

    /// Everything gets closer to its place from where it is now, so a new direction in between never jumps.
    func step(_ seconds: Double) {
        let part = 1 - exp(-min(seconds, 0.05) / 0.055)
        var rest: CGFloat = 0
        func near(_ a: R, _ b: R) -> R {
            rest = max(rest, abs(a.minY - b.minY), abs(a.height - b.height))
            func mix(_ x: CGFloat, _ y: CGFloat) -> CGFloat { x + (y - x) * part }
            return R(
                x: mix(a.minX, b.minX), y: mix(a.minY, b.minY), width: mix(a.width, b.width),
                height: mix(a.height, b.height))
        }
        area = near(area, goal)
        for b in icons where !b.isHidden { b.frame = near(b.frame, b.goal) }
        if rest < 0.4 { settle() } else { put() }
    }

    func settle() {
        clock?.invalidate()
        clock = nil
        for b in icons where b.leaving { b.removeFromSuperview() }
        icons = buttons
        area = goal
        for b in icons { b.frame = b.goal }
        panel.setFrame(goal, display: false)
        put()
    }

    private func put() {
        glass.frame = R(x: 0, y: panel.frame.maxY - area.maxY, width: area.width, height: area.height)
        line.frame = R(x: 11, y: area.height - 66, width: 46, height: 1)
        panel.invalidateShadow()
    }

    // MARK: Opening

    func hide() {
        start = nil
        until = 0
        gap = nil
        if panel.isVisible { panel.orderOut(nil) }
        hover = nil
        layout()
    }

    func highlight(_ selected: Int?) {
        if selected == hover { return }
        hover = selected
        layout()
    }

    func track(_ pt: P, _ now: Double, _ screen: NSScreen) {
        let s = screen.frame
        let edge = pt.x >= s.minX && pt.x < s.minX + 3 && pt.y > s.minY + 28 && pt.y < s.maxY - 32
        if !panel.isVisible {
            guard edge else {
                start = nil
                return
            }
            if start == nil { start = now }
            guard now - start! >= 0.14, !blocked(screen) else { return }
            screenFrame = s
            safe = screen.visibleFrame
            middle = pt.y
            area.origin.x = s.minX + 7
            reload()
            panel.orderFrontRegardless()
            until = now + 0.65
        }
        if lifted != nil || menuOpen {
            until = now + 0.65
            return
        }
        if goal.insetBy(dx: -13, dy: -12).contains(pt) {
            until = now + 0.32
            let p = glass.convert(panel.convertPoint(fromScreen: pt), from: nil)
            highlight(gap == nil ? buttons.first(where: { $0.goal.contains(p) })?.tag : nil)
        } else if now > until {
            hide()
        }
    }

    private var seen = NSPoint.zero
    /// Nothing is open and the pointer is not at the edge.
    var resting: Bool { !panel.isVisible && start == nil }
    func poll() {
        let pt = NSEvent.mouseLocation
        if resting && pt == seen { return }
        seen = pt
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(pt) }) else {
            hide()
            return
        }
        if panel.isVisible && lifted == nil && screen.frame != screenFrame { hide() }
        track(pt, ProcessInfo.processInfo.systemUptime, screen)
    }

    // MARK: Dragging onto the Dock

    private func open(_ place: Int?, _ size: Int = 1) {
        guard place != gap?.place || (place != nil && size != gap?.size) else { return }
        gap = place.map { ($0, size) }
        hover = nil
        layout()
    }

    private func isOwn(_ info: NSDraggingInfo) -> Bool {
        lifted != nil && info.draggingPasteboard.availableType(from: [Self.own]) != nil
    }

    private func apps(_ info: NSDraggingInfo) -> [String] {
        if let lifted, isOwn(info) { return [lifted] }
        if incoming.sequence != info.draggingSequenceNumber {
            let only = [NSPasteboard.ReadingOptionKey.urlReadingFileURLsOnly: true]
            let urls =
                info.draggingPasteboard.readObjects(forClasses: [NSURL.self], options: only) as? [URL] ?? []
            incoming = (info.draggingSequenceNumber, DockApps.fresh(urls.map(\.path)))
        }
        return incoming.paths
    }

    fileprivate func hold(_ info: NSDraggingInfo) -> NSDragOperation {
        let paths = apps(info)
        guard !paths.isEmpty else { return [] }
        let own = isOwn(info)
        let present = buttons.count - (lifted == nil ? 0 : 1)
        guard own || present - 2 + paths.count <= DockApps.limit else {
            let side = P(x: goal.maxX + 8, y: panel.convertPoint(toScreen: info.draggingLocation).y)
            note.say("앱은 \(DockApps.limit)개까지 넣을 수 있어요", near: side, above: false)
            return []
        }
        let y = panel.convertPoint(toScreen: info.draggingLocation).y
        let (rect, shape) = place(present)
        open(shape.place(rect.maxY - y), paths.count)
        if own { return .move }
        // Finder must not move the app itself.
        return [.link, .copy, .generic].first { info.draggingSourceOperationMask.contains($0) } ?? []
    }

    fileprivate func leave() {
        incoming.sequence = .min
        if lifted == nil {
            open(nil)
            note.hide()
        }
    }

    fileprivate func drop(_ info: NSDraggingInfo) -> Bool {
        let paths = apps(info)
        guard !paths.isEmpty, let place = gap?.place else { return false }
        DockApps.insert(paths, at: place)
        gap = nil
        lifted = nil
        until = ProcessInfo.processInfo.systemUptime + 0.65
        reload(landed: paths)
        // The icon that was dragged comes from where the pointer is, not from its old place.
        for b in buttons where paths.contains(b.path) { b.frame = b.goal }
        return true
    }

    // MARK: Dragging an icon of the Dock

    func lift(_ button: QuickButton, _ event: NSEvent) {
        let item = NSPasteboardItem()
        item.setString(button.path, forType: Self.own)
        let drag = NSDraggingItem(pasteboardWriter: item)
        drag.setDraggingFrame(button.bounds, contents: button.image)
        begin(button.path)
        button.beginDraggingSession(with: [drag], event: event, source: self)
    }

    func begin(_ path: String) {
        home = DockApps.shown.firstIndex(of: path) ?? 0
        lifted = path
        hover = nil
        gap = (home, 1)
        layout()
    }

    /// No other program gets anything from this drag.
    func draggingSession(
        _ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext
    ) -> NSDragOperation { context == .withinApplication ? .move : [] }

    func draggingSession(_ session: NSDraggingSession, movedTo screenPoint: NSPoint) {
        session.animatesToStartingPositionsOnCancelOrFail = !carry(NSEvent.mouseLocation)
    }

    /// Returns true when letting go here takes the app out.
    @discardableResult
    func carry(_ point: P) -> Bool {
        let away = !goal.insetBy(dx: -48, dy: -48).contains(point)
        if away {
            open(nil)
            note.say("제거", near: point, above: true)
        } else {
            note.hide()
            if !goal.contains(point) { open(home) }
        }
        return away
    }

    func draggingSession(
        _ session: NSDraggingSession, endedAt screenPoint: NSPoint, operation: NSDragOperation
    ) {
        // Esc ends a drag while the button is still down.
        release(NSEvent.mouseLocation, cancelled: NSEvent.pressedMouseButtons & 1 != 0)
    }

    func release(_ point: P, cancelled: Bool) {
        guard let path = lifted else { return }  // It was dropped on the Dock.
        let away = carry(point) && !cancelled
        note.hide()
        let icon = buttons.first { $0.path == path }
        let size = icon?.bounds.width ?? 46
        lifted = nil
        gap = nil
        until = ProcessInfo.processInfo.systemUptime + 0.65
        if away {
            DockApps.remove(path)
            icon?.frame = .zero
            icon?.goal = .zero
            reload()
            if let image = icon?.image, moves { note.vanish(image, at: point, size: size) }
        } else {
            layout()
            // The dragged picture has just come back here.
            if let icon { icon.frame = icon.goal }
        }
    }
}
