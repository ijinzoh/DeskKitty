import Cocoa

private let editorKey = "customWidgetFrames.v1"
private final class EditBar: NSPanel {
    override var canBecomeKey: Bool { true }
    weak var editor: LayoutEditor?
    override func sendEvent(_ e: NSEvent) {
        if e.type == .flagsChanged { editor?.updateModifiers(e.modifierFlags) }
        if e.type == .keyDown {
            if e.keyCode == 53 {
                editor?.escape()
                return
            }
            if e.keyCode == 36 || e.keyCode == 76 {
                editor?.save()
                return
            }
        }
        super.sendEvent(e)
    }
}

private final class HandleView: NSView {
    weak var editor: LayoutEditor?
    var key: Piece = .clock
    var origin = P.zero
    var original = R.zero
    var corner: Int?
    var tracking = false
    private var pressing = false
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    var dots: [P] {
        let r = bounds.insetBy(dx: 7, dy: 7)
        return [
            P(x: r.minX, y: r.minY), P(x: r.maxX, y: r.minY), P(x: r.minX, y: r.maxY),
            P(x: r.maxX, y: r.maxY),
        ]
    }
    /// The remove button takes the place of the top left grip.
    var badge: R { R(x: 0, y: bounds.maxY - 22, width: 22, height: 22) }
    private let grips = [0, 1, 3]
    func grip(_ p: P) -> Int? {
        grips.first { abs(dots[$0].x - p.x) <= 12 && abs(dots[$0].y - p.y) <= 12 }
    }
    override func resetCursorRects() {
        addCursorRect(bounds, cursor: .openHand)
        addCursorRect(badge, cursor: .pointingHand)
        for dot in grips.map({ dots[$0] }) {
            addCursorRect(R(x: dot.x - 12, y: dot.y - 12, width: 24, height: 24), cursor: .crosshair)
        }
    }
    override func draw(_ rect: R) {
        let r = bounds.insetBy(dx: 7, dy: 7)
        let tint = tracking ? color(0x9deaff) : C.white
        pill(bounds, 0, color(0xffffff, 0.004))
        pill(r, 14, color(0xffffff, tracking ? 0.055 : 0.01), color(0x242331, 0.3), 2.6)
        pill(r, 14, .clear, tint.withAlphaComponent(0.9), 1.2)
        for p in grips.map({ dots[$0] }) {
            pill(R(x: p.x - 5, y: p.y - 5, width: 10, height: 10), 5, tint, color(0x131620, 0.62), 0.8)
        }
        let spot = badge.insetBy(dx: 1, dy: 1)
        pill(spot, spot.width / 2, color(pressing ? 0xb9bcc6 : 0xeceef3), color(0x131620, 0.4), 0.8)
        pill(R(x: spot.midX - 5, y: spot.midY - 1.1, width: 10, height: 2.2), 1.1, color(0x20232c))
    }
    override func mouseDown(with event: NSEvent) {
        guard let editor else { return }
        if badge.contains(convert(event.locationInWindow, from: nil)) {
            pressing = true
            needsDisplay = true
            return
        }
        editor.startDrag()
        original = editor.frame(key)
        origin = NSEvent.mouseLocation
        corner = grip(convert(event.locationInWindow, from: nil))
        tracking = true
        needsDisplay = true
        editor.bringForward(key)
        editor.describe(key)
    }
    override func mouseDragged(with event: NSEvent) {
        guard tracking, let editor else { return }
        let p = NSEvent.mouseLocation
        editor.drag(
            key, original, corner, P(x: p.x - origin.x, y: p.y - origin.y),
            event.modifierFlags.contains(.shift), free: event.modifierFlags.contains(.option))
    }
    override func mouseUp(with event: NSEvent) {
        if pressing {
            pressing = false
            needsDisplay = true
            if badge.contains(convert(event.locationInWindow, from: nil)) { editor?.remove(key) }
            return
        }
        tracking = false
        needsDisplay = true
        editor?.stopDrag()
        if let window { window.invalidateCursorRects(for: self) }
    }
}

final class LayoutEditor: NSObject {
    unowned let app: DeskApp
    private var covers = [Piece: NSPanel]()
    private var bar: EditBar?
    private let info = NSTextField(labelWithString: "")
    private(set) var active = false
    private(set) var saved = Geometry()
    private var legacy = Geometry()
    private var profiles = ScreenProfiles()
    private var displays = [WidgetDisplay]()
    private var staged = Geometry()
    private var dirty = false
    private var savedLevel: [Piece: NSWindow.Level] = [:]
    private var ignore = [Piece: Bool]()
    /// The switches before editing. Cancel puts them back.
    private var before: (on: [String: Bool], terminals: [Piece])?
    private var fading = Set<Piece>()
    private var gallery: WidgetGallery?
    private let more = NSButton()
    private let layer = NSWindow.Level(rawValue: NSWindow.Level.floating.rawValue + 1)
    var custom: Bool { !saved.isEmpty }
    init(_ app: DeskApp) {
        self.app = app
        if !testing, let data = prefs.data(forKey: editorKey),
            let layout = try? JSONDecoder().decode(Geometry.self, from: data)
        {
            legacy = layout.filter {
                [$0.value.minX, $0.value.minY, $0.value.width, $0.value.height].allSatisfy { $0.isFinite }
                    && $0.value.width > 0 && $0.value.height > 0
            }
        }
        if !testing, let data = prefs.data(forKey: ScreenProfiles.storageKey),
            let decoded = try? JSONDecoder().decode(ScreenProfiles.self, from: data)
        {
            profiles = decoded
        }
        super.init()
        selectDisplays()
    }

    // Never replace a user-saved placement with the temporary fallback used
    // during hot-plugging. Only an explicit edit updates this configuration.
    private func selectDisplays() {
        let current = WidgetDisplay.current()
        guard !current.isEmpty, current != displays else { return }
        displays = current
        saved = profiles.resolve(current) ?? legacy
        history = profiles.history(on: current)
    }

    func persist() {
        guard displays == WidgetDisplay.current(), !displays.isEmpty else { return }
        profiles.save(saved, on: displays, history: history)
        if !testing, let data = try? JSONEncoder().encode(profiles) {
            prefs.set(data, forKey: ScreenProfiles.storageKey)
        }
    }
    func window(_ key: Piece) -> NSWindow {
        switch key {
        case .terminal, .terminal2, .terminal3, .terminal4: return app.terminal(key).panel
        case .focus: return app.focus.panel
        case .today: return app.todo.panel
        case .clock: return app.timeWidget
        case .shelf: return app.shelf.panel
        case .garden, .monitor: return app.insights.row.windows[key.rawValue - 5]
        default: return app.compact.windows[key.rawValue - 1]
        }
    }
    /// Do not create the windows of closed terminals just to ask.
    func shown(_ key: Piece) -> Bool {
        key.isTerminal ? TerminalWindows.open.contains(key) : window(key).isVisible
    }
    func frame(_ key: Piece) -> R {
        if key.isTerminal { return app.terminal(key).compactFrame }
        let box = window(key).frame
        return key.isCard ? box.insetBy(dx: 8, dy: 4) : box
    }
    var area: R { NSScreen.screens.first?.visibleFrame ?? R(x: 0, y: 0, width: 1280, height: 720) }
    func areaFor(_ p: P) -> R {
        (NSScreen.screens.first { $0.frame.contains(p) }?.visibleFrame ?? area)
    }
    var shelfBase: NSSize {
        app.shelf.horizontal
            ? NSSize(width: CGFloat(16 + max(2, entries.count) * 118), height: stripHeight)
            : NSSize(width: 240, height: shelfHeight)
    }
    func bounded(_ key: Piece, _ proposed: R, within area: R) -> R {
        DisplayLayout.bounded(key, proposed, within: area, shelf: shelfBase, horizontal: app.shelf.horizontal)
    }

    /// Saved rectangles describe visible content. Add AppKit padding only here.
    func put(_ key: Piece, _ r: R) {
        let panel = window(key)
        let box = key.isCard ? r.insetBy(dx: -8, dy: -4) : r
        switch key {
        case .terminal, .terminal2, .terminal3, .terminal4: app.terminal(key).place(box)
        case .focus: app.focus.resize(box.size)
        case .today: app.todo.resize(box.size)
        case .clock:
            if box.size != panel.frame.size {
                panel.setContentSize(box.size)
                let scale = min(Double(box.width) / 418, Double(box.height) / 216)
                app.clock.style(scale, prefs.double(forKey: "glass") / 100)
            }
        case .garden, .monitor: app.insights.row.resize(key.rawValue - 5, box.size)
        case .shelf: app.shelf.fit(box.size, logical: shelfBase)
        default: app.compact.resize(key.rawValue - 1, box.size)
        }
        if !key.isTerminal { panel.setFrameOrigin(box.origin) }
        covers[key]?.setFrame(r.insetBy(dx: -7, dy: -7), display: true)
        covers[key]?.contentView?.needsDisplay = true
    }
    func placeInsights(_ layout: Geometry) {
        let keys: [Piece] = [.garden, .monitor]
        let later: [Piece] = keys + Piece.terminals + [.focus, .today]
        let cal = frame(.calendar)
        let sky = frame(.weather)
        let region = areaFor(P(x: cal.midX, y: cal.midY)).insetBy(dx: 8, dy: 8)
        var occupied = Piece.allCases.filter {
            shown($0) && (!later.contains($0) || layout[$0] != nil)
        }.map(frame)
        for key in keys where layout[key] == nil {
            let base = key == .garden ? cal : sky
            let width = key == .garden ? min(360, max(250, base.width)) : min(240, max(170, base.width))
            let top = min(cal.minY, sky.minY) - 16
            let start = R(x: base.minX, y: top - 138, width: width, height: 138)
            func fits(_ r: R) -> Bool {
                region.contains(r) && !occupied.contains { $0.insetBy(dx: -8, dy: -8).intersects(r) }
            }
            var target = start
            if !fits(start) {
                let xs = [region.minX + 24, base.minX] + occupied.map { $0.maxX + 16 }
                let ys = [top, region.maxY - 16] + occupied.map { $0.minY - 16 }
                let possible = ys.flatMap { y in
                    xs.map { x in R(x: x, y: y - 138, width: width, height: 138) }
                }
                func distance(_ r: R) -> CGFloat { abs(r.minX - start.minX) + abs(r.maxY - top) }
                target =
                    possible.filter(fits).min { distance($0) < distance($1) }
                    ?? bounded(key, start, within: region)
            }
            put(key, target)
            if shown(key) { occupied.append(target) }
        }
        if layout[.terminal] == nil {
            let x = cal.minX
            let top = min(sky.minY, cal.minY) - 16
            let xs = [x, region.minX + 24] + occupied.map { $0.maxX + 16 }
            let ys = [top, region.maxY - 16] + occupied.map { $0.minY - 16 }
            func distance(_ r: R) -> CGFloat { abs(r.minX - x) * 2 + abs(r.maxY - top) }
            for (w, h) in [(380.0, 178.0), (320.0, 154.0), (285.0, 148.0)] {
                let choices = ys.flatMap { y in xs.map { x in R(x: x, y: y - h, width: w, height: h) } }
                let free = choices.filter { r in
                    region.contains(r) && !occupied.contains { $0.insetBy(dx: -8, dy: -8).intersects(r) }
                }
                if let target = free.min(by: { distance($0) < distance($1) }) {
                    put(.terminal, target)
                    return
                }
            }
            put(.terminal, bounded(.terminal, R(x: x, y: top - 148, width: 285, height: 148), within: region))
        }
    }
    /// The terminal that is being opened and the one it was opened from.
    var newTerminal: (key: Piece, source: Piece)?

    /// Save the current spot of a widget that was placed automatically.
    func pin(_ key: Piece) {
        guard !active, saved[key] == nil else { return }
        saved[key] = frame(key)
        persist()
    }

    /// Runs last and in this order, so adding one of these never moves an existing widget.
    private func placeExtras(_ layout: Geometry) {
        let extra = TerminalWindows.open.filter { $0 != .terminal }
        var waiting = ([.focus, .today] + extra).filter { layout[$0] == nil }
        func place(_ key: Piece, below peer: Piece, _ sizes: [NSSize]) {
            guard waiting.contains(key) else { return }
            let near = frame(peer)
            let region = areaFor(P(x: near.midX, y: near.midY))
            let occupied = Piece.allCases.filter { !waiting.contains($0) && shown($0) }.map(frame)
            let choices = sizes.map { size in
                R(x: near.minX, y: near.minY - 16 - size.height, width: size.width, height: size.height)
            }
            let free = choices.lazy.compactMap {
                DisplayLayout.vacant($0, within: region, occupied: occupied)
            }.first
            // On a full screen a new terminal lies partly over the one it came from.
            let last = key.isTerminal ? near.offsetBy(dx: 28, dy: -28) : choices[0]
            put(key, free ?? bounded(key, last, within: region))
            waiting.removeAll { $0 == key }
        }
        place(.focus, below: .weather, [FocusView.reference, Piece.focus.minimum])
        place(
            .today, below: shown(.focus) ? .focus : .weather,
            [
                NSSize(width: 240, height: 240), NSSize(width: 216, height: 178),
                NSSize(width: 184, height: 124), Piece.today.minimum,
            ])
        for key in extra {
            let source = newTerminal?.key == key ? newTerminal!.source : .terminal
            place(
                key, below: source,
                [frame(source).size, NSSize(width: 320, height: 154), Piece.terminal.minimum])
        }
    }
    func restore() {
        let regions = NSScreen.screens.map { $0.visibleFrame }
        guard !regions.isEmpty else { return }
        if !active { selectDisplays() }
        let layout = active ? staged : saved
        let owners = active ? [:] : profiles.owners(displays)
        // Keep a widget on its own screen even if a resolution change means
        // its old coordinates now intersect another display.
        func regionFor(_ key: Piece, _ r: R) -> R? {
            if let owner = owners[key], let i = displays.firstIndex(where: { $0.id == owner }),
                regions.indices.contains(i)
            {
                return regions[i]
            }
            return DisplayLayout.region(for: r, screens: regions)
        }
        for (key, r) in layout where !key.isTerminal || shown(key) {
            guard let region = regionFor(key, r) else { continue }
            put(key, bounded(key, r, within: region))
        }
        placeInsights(layout)
        placeExtras(layout)
        // Leave intentional overlaps alone. Displaced widgets get a temporary
        // position, so plugging a monitor back in restores the user's arrangement.
        let visible = Piece.allCases.filter(shown)
        let displaced = visible.filter { key in
            let r = layout[key] ?? frame(key)
            let box = key.isCard ? r.insetBy(dx: -8, dy: -4) : r
            return regionFor(key, r)?.contains(box) != true
        }
        var occupied = visible.filter { !displaced.contains($0) }.map(frame)
        for key in displaced {
            let r = layout[key] ?? frame(key)
            guard let region = regionFor(key, r) else { continue }
            let clamped = bounded(key, r, within: region)
            let smaller = bounded(key, R(origin: clamped.origin, size: key.minimum), within: region)
            let target =
                DisplayLayout.vacant(clamped, within: region, occupied: occupied)
                ?? DisplayLayout.vacant(smaller, within: region, occupied: occupied) ?? clamped
            put(key, target)
            occupied.append(target)
        }
    }

    private var history = PushHistory()
    private var draftHistory = PushHistory()
    private var dragBase: Geometry?
    private var dragHistory = PushHistory()
    private var lastInput: (Piece, R, Int?, P)?
    private var motion: Timer?
    private var targets = Geometry()
    private let mode = NSPopUpButton(frame: .zero, pullsDown: false)
    var smart: Bool { !prefs.bool(forKey: "freePlacement") }

    func setSmart(_ enabled: Bool) {
        prefs.set(!enabled, forKey: "freePlacement")
        if active { hint() }
        app.rebuild()
    }
    @objc private func chooseMode(_ sender: NSPopUpButton) { setSmart(sender.indexOfSelectedItem == 0) }

    func startDrag() {
        finishMotion()
        closeGallery()
        var origin = staged
        // Reset preview intentionally has no saved frames yet.
        for key in covers.keys where origin[key] == nil { origin[key] = frame(key) }
        dragBase = origin
        dragHistory = draftHistory
        lastInput = nil
    }
    func updateModifiers(_ flags: NSEvent.ModifierFlags) {
        guard let (key, start, corner, delta) = lastInput else { return }
        drag(key, start, corner, delta, flags.contains(.shift), free: flags.contains(.option))
    }
    func stopDrag() {
        dragBase = nil
        lastInput = nil
        hint()
    }

    private func finishMotion() {
        motion?.invalidate()
        motion = nil
        for (key, destination) in targets { put(key, destination) }
        targets.removeAll()
    }

    private func stepMotion() {
        for (key, destination) in targets {
            let current = frame(key)
            let dx = destination.minX - current.minX
            let dy = destination.minY - current.minY
            if max(abs(dx), abs(dy)) <= 2 {
                put(key, destination)
                targets[key] = nil
            } else {
                put(key, current.offsetBy(dx: round(dx * 0.46), dy: round(dy * 0.46)))
            }
        }
        if targets.isEmpty { finishMotion() }
    }

    /// The dragged widget tracks the cursor. Peers follow the latest destination
    /// from their current position, with no queued animations or idle timer.
    private func preview(_ next: Geometry, root: Piece, animate: Bool) {
        for (key, r) in next where covers[key] != nil && staged[key] != r {
            if !animate || key == root || frame(key).size != r.size {
                targets[key] = nil
                put(key, r)
            } else {
                targets[key] = r
            }
        }
        staged = next
        if !targets.isEmpty && motion == nil {
            let timer = Timer(timeInterval: 1.0 / 60, repeats: true) { [weak self] _ in self?.stepMotion() }
            motion = timer
            RunLoop.main.add(timer, forMode: .common)
        }
    }

    private func resolve(
        _ key: Piece, start: R, proposal: R, in region: R,
        frames: Geometry, memory: inout PushHistory, automatic: Bool,
        snap: Bool, corner: Int?, proportional: Bool
    ) -> Geometry {
        var next = frames
        guard automatic else {
            memory.forget(key)
            next[key] = proposal
            return next
        }
        let local = frames.filter { piece, box in
            piece == key || (shown(piece) && region.contains(P(x: box.midX, y: box.midY)))
        }
        var base = memory.resting(key, in: local)
        if !region.contains(start) || !base.values.allSatisfy({ region.contains($0) }) { base = local }
        if !region.contains(start) { base[key] = proposal }
        let peers = Piece.allCases.compactMap { $0 == key ? nil : base[$0] }
        var requested =
            snap && proposal != start
            ? SmartLayout.snap(proposal, against: peers, corner: corner, proportional: proportional)
            : proposal
        if snap, let home = base[key], abs(home.minX - proposal.minX) <= 3,
            abs(home.minY - proposal.minY) <= 3, abs(home.width - proposal.width) <= 3,
            abs(home.height - proposal.height) <= 3, corner != nil
        {
            requested = home
        }
        let target = bounded(key, requested, within: region)
        guard
            let result = SmartLayout.fit(
                key, from: start, to: target, base: base, area: region,
                bound: { self.bounded(key, $0, within: region) })
        else { return frames }
        next.merge(result) { _, new in new }
        memory.record(key, base: base, result: result)
        return next
    }

    func resetPlacement(_ key: Piece) {
        history.forget(key)
        if saved.removeValue(forKey: key) != nil { persist() }
    }
    func preset(_ key: Piece, size: NSSize) {
        guard let start = saved[key] else { return }
        var r = start
        r.origin.y = r.maxY - size.height
        r.size = size
        let region = areaFor(P(x: start.midX, y: start.midY))
        var memory = history
        var frames = saved
        for item in Piece.allCases where shown(item) && frames[item] == nil {
            frames[item] = frame(item)
        }
        saved = resolve(
            key, start: start, proposal: bounded(key, r, within: region), in: region,
            frames: frames, memory: &memory, automatic: smart && !NSEvent.modifierFlags.contains(.option),
            snap: false, corner: 1, proportional: false)
        history = memory
        persist()
    }
    func resetAll() {
        history = PushHistory()
        saved.removeAll()
        persist()
        app.apply()
    }
    func drag(
        _ key: Piece, _ start: R, _ corner: Int?, _ delta: P, _ proportional: Bool = false, free: Bool = false
    ) {
        guard active else { return }
        var r = start
        if let corner {
            let left = corner % 2 == 0
            let lower = corner < 2
            let dx = left ? -delta.x : delta.x
            let dy = lower ? -delta.y : delta.y
            var w = max(key.minimum.width, start.width + dx)
            var h = max(key.minimum.height, start.height + dy)
            if key == .clock || key == .shelf || proportional {
                let relative =
                    (start.width * dx + start.height * dy)
                    / (start.width * start.width + start.height * start.height)
                let scale = max(
                    1 + relative, key.minimum.width / start.width, key.minimum.height / start.height)
                w = start.width * scale
                h = start.height * scale
            }
            r = R(
                x: left ? start.maxX - w : start.minX, y: lower ? start.maxY - h : start.minY, width: w,
                height: h)
            let region = areaFor(P(x: start.midX, y: start.midY))
            r = bounded(key, r, within: region)
            if left { r.origin.x = start.maxX - r.width }
            if lower { r.origin.y = start.maxY - r.height }
            r = bounded(key, r, within: region)
        } else {
            r = r.offsetBy(dx: delta.x, dy: delta.y)
            r = bounded(key, r, within: areaFor(P(x: r.midX, y: r.midY)))
        }
        let base = dragBase ?? staged
        var memory = dragBase != nil ? dragHistory : draftHistory
        if dragBase != nil { lastInput = (key, start, corner, delta) }
        let region = areaFor(P(x: r.midX, y: r.midY))
        let next = resolve(
            key, start: start, proposal: r, in: region, frames: base, memory: &memory,
            automatic: smart && !free, snap: true, corner: corner,
            proportional: proportional || key == .clock || key == .shelf)
        draftHistory = memory
        dirty = true
        let animate = !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion && !testing
        preview(next, root: key, animate: animate)
        describe(key)
        if smart && free { info.stringValue = "⌥ 자유 배치" }
    }
    /// Only Save commits the preview to the active display profile.
    func begin() {
        guard !active else { return }
        for console in app.consoles.values { console.collapse() }
        app.dock.hide()
        active = true
        dirty = false
        staged = saved
        draftHistory = history
        before = (
            Dictionary(
                uniqueKeysWithValues: Piece.kinds.map { ($0.switchKey, prefs.bool(forKey: $0.switchKey)) }),
            TerminalWindows.list
        )
        for key in Piece.allCases where shown(key) {
            staged[key] = frame(key)
            cover(key)
        }
        showBar()
        app.rebuild()
        if covers.isEmpty { openGallery() }
    }

    /// Lift a widget over other windows and put the handles on it.
    private func cover(_ key: Piece) {
        let panel = window(key)
        if savedLevel[key] == nil {
            savedLevel[key] = panel.level
            ignore[key] = panel.ignoresMouseEvents
        }
        lift(panel)
        panel.orderFrontRegardless()
        let rect = frame(key).insetBy(dx: -7, dy: -7)
        let cover = NSPanel(
            contentRect: rect, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered,
            defer: false)
        cover.title = key.label + " 편집"
        cover.isReleasedWhenClosed = false
        cover.hidesOnDeactivate = false
        cover.isOpaque = false
        cover.backgroundColor = .clear
        cover.level = layer
        cover.collectionBehavior = [.canJoinAllSpaces, .ignoresCycle]
        let handle = HandleView(frame: R(origin: .zero, size: rect.size))
        handle.key = key
        handle.editor = self
        handle.toolTip = "드래그해서 이동 · 모서리를 끌어서 크기 조절 · −를 눌러 빼기"
        handle.setAccessibilityLabel(cover.title)
        handle.setAccessibilityCustomActions([
            NSAccessibilityCustomAction(name: "위젯 빼기") { [weak self] in
                self?.remove(key)
                return true
            }
        ])
        cover.contentView = handle
        cover.orderFrontRegardless()
        covers[key] = cover
    }

    private func lift(_ panel: NSWindow) {
        panel.ignoresMouseEvents = true
        panel.level = .floating
    }

    // Adding and removing. The switches change at once, and Cancel puts them back.

    private func wanted(_ key: Piece) -> Bool {
        key.isTerminal ? TerminalWindows.open.contains(key) : prefs.bool(forKey: key.switchKey)
    }

    /// What the gallery offers. Another terminal can be added until there are four.
    var addable: [Piece] {
        Piece.kinds.filter {
            $0 == .terminal ? TerminalWindows.open.isEmpty || !TerminalWindows.full : !wanted($0)
        }
    }

    /// Off in the checks, except in the one for this animation.
    private var fades = !testing
    private var animated: Bool {
        fades && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    }

    /// A reset preview has no frames of its own yet. Hold the widgets where they are.
    private func hold() {
        finishMotion()
        for key in covers.keys where staged[key] == nil { staged[key] = frame(key) }
        dirty = true
    }

    /// Take a widget off the desktop. Its contents and its place are kept.
    func remove(_ key: Piece) {
        guard active, covers[key] != nil else { return }
        let several = key.isTerminal && TerminalWindows.open.count > 1
        if several && !app.mayClose(key) { return }
        hold()
        if several {
            TerminalWindows.save(TerminalWindows.list.filter { $0 != key })
        } else {
            prefs.set(false, forKey: key.switchKey)
        }
        let cover = covers.removeValue(forKey: key)
        cover?.orderOut(nil)
        // It is still handling the click on its button.
        DispatchQueue.main.async { withExtendedLifetime(cover) {} }
        guard animated else { return refresh() }
        let panel = window(key)
        fading.insert(key)
        updateBar()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.16
            panel.animator().alphaValue = 0
        } completionHandler: { [weak self] in
            guard let self, self.fading.contains(key) else { return }
            if self.active { self.refresh() }
            self.endFade(key)
        }
    }

    private func endFade(_ key: Piece) {
        guard fading.remove(key) != nil else { return }
        window(key).alphaValue = 1
    }

    func add(_ kind: Piece) {
        guard active, addable.contains(kind) else { return }
        if kind == .garden && Profile.login.isEmpty && !testing {
            app.chooseGitHub { [weak self] in self?.turnOn(.garden) }
        } else {
            turnOn(kind)
        }
    }

    private func turnOn(_ kind: Piece) {
        guard active else { return }
        for key in fading { endFade(key) }
        hold()
        if kind == .terminal && !TerminalWindows.open.isEmpty {
            let list = TerminalWindows.list
            guard let key = Piece.terminals.first(where: { !list.contains($0) }) else { return }
            TerminalWindows.save(list + [key])
            newTerminal = (key, list[0])
        } else {
            prefs.set(true, forKey: kind.switchKey)
        }
        refresh()
        newTerminal = nil
    }

    /// Show what is switched on, give new widgets a free place and handles.
    private func refresh() {
        app.apply()
        let new = Piece.allCases.filter { covers[$0] == nil && shown($0) }
        var occupied = covers.keys.map(frame)
        for key in new {
            draftHistory.forget(key)
            let r = staged[key] ?? frame(key)
            let region = areaFor(P(x: r.midX, y: r.midY))
            let small = bounded(key, R(origin: r.origin, size: key.minimum), within: region)
            let free =
                occupied.contains { $0.intersects(r) }
                ? DisplayLayout.vacant(r, within: region, occupied: occupied)
                    ?? DisplayLayout.vacant(small, within: region, occupied: occupied) : nil
            let spot = free ?? bounded(key, r, within: region)
            staged[key] = spot
            put(key, spot)
            occupied.append(spot)
            cover(key)
            if animated {
                let panel = window(key)
                panel.alphaValue = 0
                NSAnimationContext.runAnimationGroup { context in
                    context.duration = 0.2
                    panel.animator().alphaValue = 1
                }
            }
        }
        // Switching a widget also resets the level of its neighbours.
        for key in covers.keys { lift(window(key)) }
        updateBar()
    }

    func revertVisibility() {
        guard active, let before else { return }
        for (key, on) in before.on where prefs.bool(forKey: key) != on { prefs.set(on, forKey: key) }
        if TerminalWindows.list != before.terminals { TerminalWindows.save(before.terminals) }
    }

    private func updateBar() {
        more.isEnabled = !addable.isEmpty
        more.toolTip = more.isEnabled ? "바탕화면에 없는 위젯을 미리 보고 넣습니다." : "모든 위젯이 나와 있습니다."
        if gallery != nil { if addable.isEmpty { closeGallery() } else { fillGallery() } }
        hint()
    }

    @objc private func toggleGallery() { if gallery == nil { openGallery() } else { closeGallery() } }

    private func openGallery() {
        guard active, gallery == nil, !addable.isEmpty, let bar else { return }
        let panel = WidgetGallery(level: bar.level) { [weak self] in self?.add($0) }
        gallery = panel
        fillGallery()
        if animated {
            panel.alphaValue = 0
            NSAnimationContext.runAnimationGroup { context in
                context.duration = 0.16
                panel.animator().alphaValue = 1
            }
        }
        bar.addChildWindow(panel, ordered: .above)  // It follows the bar when that is dragged.
    }

    private func fillGallery() {
        guard let bar else { return }
        gallery?.show(
            addable, several: !TerminalWindows.open.isEmpty, beside: bar.frame,
            within: areaFor(P(x: bar.frame.midX, y: bar.frame.midY)))
    }

    private func closeGallery() {
        guard let panel = gallery else { return }
        gallery = nil
        bar?.removeChildWindow(panel)
        panel.orderOut(nil)
    }

    func escape() { if gallery != nil { closeGallery() } else { cancel() } }
    func bringForward(_ key: Piece) {
        window(key).orderFrontRegardless()
        covers[key]?.orderFrontRegardless()
    }
    func describe(_ key: Piece) {
        let r = frame(key)
        info.stringValue = "\(key.label)    \(Int(r.width)) × \(Int(r.height)) pt"
    }
    func hint() {
        mode.selectItem(at: smart ? 0 : 1)
        if covers.isEmpty {
            info.stringValue = "위젯 추가를 눌러 고르세요"
            return
        }
        info.stringValue = smart ? "⌥ 누르는 동안 자유 배치" : "모서리를 끌어 크기 조절"
    }
    private func showBar() {
        let rect = R(x: round(area.midX - 330), y: area.minY + 16, width: 660, height: 52)
        let p = EditBar(contentRect: rect, styleMask: [.borderless], backing: .buffered, defer: false)
        p.editor = self
        p.isReleasedWhenClosed = false
        p.isOpaque = false
        p.backgroundColor = .clear
        p.title = "위젯 편집"
        p.hidesOnDeactivate = false
        p.isMovableByWindowBackground = true
        p.hasShadow = true
        p.level = NSWindow.Level(rawValue: layer.rawValue + 1)
        p.collectionBehavior = [.canJoinAllSpaces, .ignoresCycle]
        let base = NSVisualEffectView(frame: R(origin: .zero, size: rect.size))
        base.material = .hudWindow
        base.appearance = NSAppearance(named: .darkAqua)
        base.state = .active
        base.maskImage = glassMask(22)
        p.contentView = base
        mode.removeAllItems()
        mode.addItems(withTitles: ["스마트 배치", "자유 배치"])
        mode.frame = R(x: 12, y: 12, width: 124, height: 28)
        mode.target = self
        mode.action = #selector(chooseMode(_:))
        mode.setAccessibilityLabel("위젯 배치 방식")
        mode.toolTip = "스마트 배치에서는 주변 위젯이 자동으로 자리를 옮깁니다."
        base.addSubview(mode)
        info.frame = R(x: 144, y: 16, width: 186, height: 19)
        info.textColor = .white
        info.font = NSFont.systemFont(ofSize: 12.5, weight: .medium)
        hint()
        base.addSubview(info)
        for (title, x, w, action) in [
            ("초기화", 447, 68, #selector(resetPreview)), ("취소", 517, 60, #selector(cancel)),
            ("완료", 579, 68, #selector(save)),
        ] {
            let button = NSButton(title: title, target: self, action: action)
            button.frame = R(x: x, y: 10, width: w, height: 32)
            if title == "완료" { button.keyEquivalent = "\r" }
            base.addSubview(button)
        }
        more.title = "위젯 추가"
        more.image = NSImage(systemSymbolName: "plus", accessibilityDescription: nil)
        more.imagePosition = .imageLeading
        more.bezelStyle = .rounded
        more.target = self
        more.action = #selector(toggleGallery)
        more.frame = R(x: 337, y: 10, width: 108, height: 32)
        base.addSubview(more)
        bar = p
        updateBar()
        if !testing { NSApp.activate(ignoringOtherApps: true) }
        p.makeKeyAndOrderFront(nil)
    }
    @objc func resetPreview() {
        guard active else { return }
        finishMotion()
        stopDrag()
        draftHistory = PushHistory()
        staged.removeAll()
        app.arrange()
        app.shelf.place()
        placeInsights([:])
        placeExtras([:])
        for (key, cover) in covers {
            cover.setFrame(frame(key).insetBy(dx: -7, dy: -7), display: true)
        }
        dirty = true
        hint()
    }
    @objc func save() { end(true) }
    @objc func cancel() { end(false) }
    private func end(_ commit: Bool) {
        guard active else { return }
        finishMotion()
        stopDrag()
        closeGallery()
        if !commit { revertVisibility() }
        active = false
        before = nil
        for key in fading { endFade(key) }
        for (key, level) in savedLevel {
            let panel = window(key)
            panel.level = level
            panel.ignoresMouseEvents = ignore[key] ?? false
        }
        // Removed terminals end now, and those added before Cancel go again.
        for key in Piece.terminals where !TerminalWindows.list.contains(key) {
            app.endTerminal(key)
            staged[key] = nil
        }
        if commit && dirty && displays == WidgetDisplay.current() {
            saved = staged
            history = draftHistory
            persist()
        }
        bar?.orderOut(nil)
        bar = nil
        for cover in covers.values { cover.orderOut(nil) }
        covers.removeAll()
        savedLevel.removeAll()
        ignore.removeAll()
        staged.removeAll()
        app.apply()
    }
}

#if DESKKITTY_TESTS
    extension LayoutEditor {
        private func checkSmartGesture() {
            guard testing, area.width >= 1460, area.height >= 790 else { return }
            let initial = saved
            let y = area.maxY - 24
            let x = area.minX + 32
            let first: Geometry = [
                .clock: R(x: x, y: y - 300, width: 581, height: 300),
                .calendar: R(x: x - 2, y: y - 376, width: 305, height: 60),
                .weather: R(x: x + 325, y: y - 376, width: 141, height: 62),
                .reminders: R(x: x - 1, y: y - 520, width: 289, height: 130),
            ]
            saved = first
            let second = NSScreen.screens.dropFirst().first?.visibleFrame
            let right = second ?? area
            let col = right.minX + (second == nil ? 880 : 32)
            var top = right.maxY - 24
            for key in [Piece.monitor, .garden, .terminal, .shelf, .focus] {
                let size = frame(key).size
                saved[key] = R(x: col, y: top - size.height, width: size.width, height: size.height)
                top -= size.height + 16
            }
            // Beside the column, because all six do not fit under each other.
            let small = Piece.today.minimum
            saved[.today] = R(
                x: right.maxX - 24 - small.width, y: right.maxY - 24 - small.height, width: small.width,
                height: small.height)
            persist()
            app.apply()
            let original = saved
            begin()
            precondition(smart && mode.indexOfSelectedItem == 0)
            precondition(
                info.intrinsicContentSize.width <= info.frame.width && mode.frame.maxX < info.frame.minX)
            startDrag()
            let clock = frame(.clock)
            drag(.clock, clock, 1, P(x: 193, y: -100))
            let pushed = staged
            for key in [Piece.calendar, .weather, .reminders] {
                precondition(frame(key) == first[key]!.offsetBy(dx: 0, dy: -100))
            }
            for key in [Piece.monitor, .garden, .terminal, .shelf, .focus, .today] {
                precondition(staged[key] == original[key])
            }
            preview(original, root: .clock, animate: true)
            stepMotion()
            let midway = frame(.calendar).minY
            precondition(midway > pushed[.calendar]!.minY && midway < first[.calendar]!.minY)
            preview(pushed, root: .clock, animate: true)
            for _ in 0..<20 where motion != nil { stepMotion() }
            precondition(motion == nil && frame(.calendar) == pushed[.calendar])
            updateModifiers(.option)
            precondition(frame(.calendar) == first[.calendar] && frame(.clock).intersects(frame(.calendar)))
            updateModifiers([])
            precondition(staged == pushed)
            drag(.clock, clock, 1, .zero)
            precondition(staged == original)
            drag(.clock, clock, 1, P(x: 193, y: -100))
            stopDrag()
            save()
            precondition(saved == pushed)
            let archive = try! JSONEncoder().encode(profiles)
            profiles = try! JSONDecoder().decode(ScreenProfiles.self, from: archive)
            history = profiles.history(on: displays)
            begin()
            startDrag()
            drag(.clock, frame(.clock), 1, P(x: -193, y: 100))
            precondition(staged == original)
            cancel()
            precondition(saved == pushed && frame(.calendar) == pushed[.calendar])
            preset(.clock, size: clock.size)
            app.apply()
            precondition(saved == original)
            begin()
            mode.selectItem(at: 1)
            chooseMode(mode)
            precondition(!smart && info.intrinsicContentSize.width <= info.frame.width)
            startDrag()
            drag(.clock, clock, 1, P(x: 193, y: -100))
            precondition(frame(.calendar) == first[.calendar])
            stopDrag()
            mode.selectItem(at: 0)
            chooseMode(mode)
            cancel()
            precondition(smart && saved == original)
            print("PASS interrupted animated preview, immediate preview, mode selector and rollback")
            history = PushHistory()
            saved = initial
            persist()
            app.apply()
            print("PASS smart drag, Option bypass, reverse, cancel, persisted preset and display isolation")
        }
        /// Remove, add, cancel and save. The pictures of the editor are looked at by hand.
        private func checkGallery() {
            func require(_ flag: Bool, _ line: Int = #line) {
                if !flag {
                    print("Gallery test failure", line)
                    exit(45)
                }
            }
            func shot(_ view: NSView, _ name: String) {
                view.layoutSubtreeIfNeeded()
                let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
                view.cacheDisplay(in: view.bounds, to: rep)
                let data = rep.representation(using: .png, properties: [:])!
                try! data.write(to: URL(fileURLWithPath: name + ".png"))
            }
            func click(_ view: NSView, _ at: P) {
                for kind in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                    let e = NSEvent.mouseEvent(
                        with: kind, location: at, modifierFlags: [], timestamp: 0,
                        windowNumber: view.window!.windowNumber, context: nil, eventNumber: 0, clickCount: 1,
                        pressure: 1)!
                    if kind == .leftMouseDown { view.mouseDown(with: e) } else { view.mouseUp(with: e) }
                }
            }
            func boxes() -> Geometry {
                Dictionary(uniqueKeysWithValues: Piece.allCases.filter(shown).map { ($0, frame($0)) })
            }
            func minus(_ key: Piece) {
                let handle = covers[key]!.contentView as! HandleView
                require(handle.grip(P(x: handle.badge.midX, y: handle.badge.midY)) == nil)
                click(handle, P(x: handle.badge.midX, y: handle.badge.midY))
            }
            let start = boxes()
            require(start.count == Piece.kinds.count)
            begin()
            shot(bar!.contentView!, "edit-bar")
            shot(covers[.monitor]!.contentView!, "edit-handle")
            require(more.isEnabled && addable == [.terminal])
            for key in Piece.kinds {
                let peers = boxes().filter { $0.key != key }
                minus(key)
                require(!shown(key) && covers[key] == nil && boxes() == peers && active)
                for peer in peers.keys { require(window(peer).level == .floating) }
            }
            require(covers.isEmpty && addable == Piece.kinds && info.stringValue.contains("위젯 추가"))
            cancel()
            require(boxes() == start && !custom)

            begin()
            for key in Piece.kinds { remove(key) }
            save()
            require(Piece.kinds.allSatisfy { window($0).level < .floating })
            require(boxes().isEmpty && Piece.kinds.allSatisfy { !prefs.bool(forKey: $0.switchKey) })
            require(status.items[2].isEnabled)
            begin()
            require(gallery?.isVisible == true && gallery!.cards.map(\.key) == Piece.kinds)
            require(area.contains(gallery!.frame) && !gallery!.frame.intersects(bar!.frame))
            shot(gallery!.contentView!, "gallery-all")
            for key in Piece.kinds {
                gallery!.cards.first { $0.key == key }!.performClick(nil)
                require(shown(key) && covers[key] != nil && window(key).level == .floating)
            }
            require(boxes() == start)
            shot(gallery!.contentView!, "gallery-terminal")
            require(gallery!.cards.map(\.key) == [.terminal])
            escape()
            require(gallery == nil && active)

            // Terminals are added one by one. Cancel ends the new ones, Save the removed ones.
            for count in 2...4 {
                add(.terminal)
                require(TerminalWindows.open.count == count && covers.count == start.count + count - 1)
            }
            require(!more.isEnabled && addable.isEmpty)
            let first = app.console
            minus(.terminal)
            require(TerminalWindows.open == [.terminal2, .terminal3, .terminal4] && more.isEnabled)
            save()
            require(app.console !== first && !shown(.terminal))
            begin()
            remove(.terminal3)
            add(.terminal)
            require(shown(.terminal) && app.consoles[.terminal3] != nil)
            cancel()
            require(TerminalWindows.open == [.terminal2, .terminal3, .terminal4])
            require(!shown(.terminal) && shown(.terminal3))
            begin()
            for key in [Piece.terminal2, .terminal3, .terminal4] { remove(key) }
            require(!prefs.bool(forKey: "terminalOn"))
            save()
            TerminalWindows.save([.terminal])
            prefs.set(true, forKey: "terminalOn")
            resetAll()

            // A place that was taken meanwhile is not used again.
            begin()
            remove(.weather)
            let old = staged[.weather]!
            startDrag()
            drag(
                .monitor, frame(.monitor), nil,
                P(x: old.minX - frame(.monitor).minX, y: old.minY - frame(.monitor).minY), free: true)
            stopDrag()
            add(.weather)
            let others = boxes().filter { $0.key != .weather }.values
            require(!others.contains { $0.intersects(frame(.weather)) })
            cancel()
            require(boxes() == start && !custom)
            begin()
            for key in [Piece.garden, .terminal, .today] { remove(key) }
            openGallery()
            picture()
            // The whole way of a click: the button follows the mouse until it is released.
            let card = gallery!.cards.first { $0.key == .today }!
            let events = [NSEvent.EventType.leftMouseDown, .leftMouseUp].map {
                NSEvent.mouseEvent(
                    with: $0, location: P(x: card.frame.midX, y: card.frame.midY), modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: gallery!.windowNumber,
                    context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
            }
            NSApp.postEvent(events[1], atStart: true)
            NSApp.sendEvent(events[0])
            require(shown(.today) && gallery!.cards.map(\.key) == [.garden, .terminal])
            cancel()

            // With the animation, also when it is interrupted.
            func pause(_ seconds: Double) {
                RunLoop.main.run(until: Date().addingTimeInterval(seconds))
            }
            fades = true
            begin()
            remove(.weather)
            require(covers[.weather] == nil && fading == [.weather])
            pause(0.5)
            require(!shown(.weather) && fading.isEmpty && window(.weather).alphaValue == 1)
            add(.weather)
            pause(0.5)
            require(shown(.weather) && window(.weather).alphaValue == 1)
            remove(.weather)
            add(.weather)
            require(shown(.weather) && covers[.weather] != nil)
            remove(.focus)
            cancel()
            pause(0.5)
            require(boxes() == start && start.keys.allSatisfy { window($0).alphaValue == 1 })
            fades = false
            print("PASS remove badge, gallery with previews, free places, terminals, cancel and save")
        }
        private var status: NSMenu { app.status.menu! }

        /// The picture for the README: two widgets in editing, the gallery and the bar.
        private func picture() {
            func draw(_ view: NSView, _ x: CGFloat, _ y: CGFloat) {
                let rep = NSBitmapImageRep(
                    bitmapDataPlanes: nil, pixelsWide: Int(view.bounds.width) * 3,
                    pixelsHigh: Int(view.bounds.height) * 3, bitsPerSample: 8, samplesPerPixel: 4,
                    hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0,
                    bitsPerPixel: 0)!
                rep.size = view.bounds.size
                view.cacheDisplay(in: view.bounds, to: rep)
                let box = R(origin: P(x: x, y: y), size: view.bounds.size)
                NSGraphicsContext.saveGraphicsState()
                NSBezierPath(roundedRect: box, xRadius: 22, yRadius: 22).addClip()
                rep.draw(in: box)
                NSGraphicsContext.restoreGraphicsState()
            }
            let size = NSSize(width: 760, height: 492)
            let image = bitmap(size) {
                NSGradient(colors: [color(0x162f49), color(0x387272), color(0x9bb79b)])!
                    .draw(in: R(origin: .zero, size: size), angle: 28)
                for (key, tile, x) in [
                    (Piece.weather, WidgetPreview.weather(), 129.0), (.monitor, sampleMonitor(), 361.0),
                ] {
                    let box = R(x: x, y: 342, width: key == .weather ? 212 : 270, height: 120)
                    WidgetPreview.tile(tile, in: box)
                    let handle = HandleView(frame: R(origin: .zero, size: box.insetBy(dx: -7, dy: -7).size))
                    let ctx = NSGraphicsContext.current!.cgContext
                    ctx.saveGState()
                    ctx.translateBy(x: box.minX - 7, y: box.minY - 7)
                    handle.draw(handle.bounds)
                    ctx.restoreGState()
                }
                let list = gallery!.contentView!
                draw(list, (size.width - list.bounds.width) / 2, 90)
                draw(bar!.contentView!, 50, 22)
            }
            let data = NSBitmapImageRep(cgImage: image).representation(
                using: .jpeg, properties: [.compressionFactor: 0.92])!
            try! data.write(to: URL(fileURLWithPath: "widget-add.jpg"))
        }

        func runChecks() {
            guard testing else { return }
            ScreenProfiles.checkLayouts()
            func require(_ flag: Bool, _ line: Int = #line) {
                if !flag {
                    print("Editor test failure", line)
                    exit(44)
                }
            }
            func boxes() -> Geometry {
                Dictionary(uniqueKeysWithValues: Piece.allCases.filter(shown).map { ($0, frame($0)) })
            }
            SmartLayout.check()
            checkGallery()
            checkSmartGesture()
            let initial = boxes()
            setSmart(false)
            begin()
            require(active && covers.count == Piece.allCases.filter(shown).count && bar?.isVisible == true)
            for key in Piece.allCases where shown(key) {
                guard let handle = covers[key]?.contentView as? HandleView else { exit(46) }
                require(
                    handle.grip(handle.dots[1]) == 1
                        && handle.grip(P(x: handle.bounds.midX, y: handle.bounds.midY)) == nil)
                let before = boxes()
                let old = frame(key)
                drag(key, old, nil, P(x: 27, y: -12))
                require(frame(key).minX == old.minX + 27)
                drag(key, frame(key), 1, P(x: 45, y: -21))
                require(frame(key).width > old.width && frame(key).height > old.height)
                for other in Piece.allCases where other != key && shown(other) {
                    require(before[other] == frame(other))
                }
                let resized = frame(key)
                drag(key, resized, nil, P(x: -4000, y: 3500))
                require(area.contains(window(key).frame))
                drag(key, resized, nil, P(x: 0, y: 0))
            }
            let edited = boxes()
            save()
            require(!active && custom && boxes() == edited)
            let restored = try! JSONDecoder().decode(Geometry.self, from: JSONEncoder().encode(saved))
            require(restored == saved)
            begin()
            resetPreview()
            require(boxes() == initial)
            cancel()
            require(boxes() == edited)
            begin()
            resetPreview()
            save()
            require(!custom && boxes() == initial)
            require(
                app.timeWidget.ignoresMouseEvents && !app.compact.windows[0].ignoresMouseEvents
                    && !app.shelf.panel.ignoresMouseEvents)
            setSmart(true)
            print("PASS independent move/resize, boundaries, save, restore, cancel and reset")
        }
    }

#endif
