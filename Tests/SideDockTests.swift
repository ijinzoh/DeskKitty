import Cocoa

/// A drag as the Dock gets it from macOS.
private final class SampleDrag: NSObject, NSDraggingInfo {
    let draggingPasteboard = NSPasteboard(name: .init("org.deskkitty.checks." + UUID().uuidString))
    var draggingLocation = P.zero
    let draggingSequenceNumber: Int
    private static var count = 0
    init(_ items: [NSPasteboardWriting]) {
        Self.count += 1
        draggingSequenceNumber = Self.count
        draggingPasteboard.clearContents()
        draggingPasteboard.writeObjects(items)
    }
    var draggingDestinationWindow: NSWindow? { nil }
    var draggingSourceOperationMask: NSDragOperation { [.copy, .link, .generic, .move] }
    var draggedImageLocation: NSPoint { draggingLocation }
    var draggedImage: NSImage? { nil }
    var draggingSource: Any? { nil }
    var draggingFormation = NSDraggingFormation.default
    var animatesToDestination = false
    var numberOfValidItemsForDrop = 1
    var springLoadingHighlight: NSSpringLoadingHighlight { .none }
    func slideDraggedImage(to screenPoint: NSPoint) {}
    func enumerateDraggingItems(
        options: NSDraggingItemEnumerationOptions, for view: NSView?, classes: [AnyClass],
        searchOptions: [NSPasteboard.ReadingOptionKey: Any],
        using block: (NSDraggingItem, Int, UnsafeMutablePointer<ObjCBool>) -> Void
    ) {}
    func resetSpringLoading() {}
}

extension SideDock {
    /// The numbers are from macOS 26 on a screen with a camera.
    func checkFullScreen(_ s: NSScreen) {
        let screen = R(x: 0, y: 0, width: 1470, height: 956)
        let icons = Int(CGWindowLevelForKey(.desktopIconWindow))
        func fills(_ desktop: Bool, _ layer: Int, _ frame: R, _ owner: pid_t = 7, notch: CGFloat = 33) -> Bool
        {
            var windows = [FullScreen.Window(owner: owner, layer: layer, frame: frame)]
            windows.append(.init(owner: 2, layer: 20, frame: screen))  // The Dock of macOS
            if desktop { windows.append(.init(owner: 1, layer: icons, frame: screen)) }
            return FullScreen.fills(screen, notch: notch, windows, front: 7, finder: 1)
        }
        let below = R(x: 0, y: 33, width: 1470, height: 923)
        precondition(fills(false, 0, below) && fills(false, 0, below, 8), "full screen")
        precondition(!fills(true, 0, below), "zoomed without the Dock of macOS")
        precondition(!fills(true, 0, R(x: 0, y: 33, width: 1470, height: 838)), "zoomed")
        precondition(fills(true, 3, screen) && !fills(true, 3, screen, 8), "a game over the desktop")
        precondition(!fills(false, 0, R(x: 0, y: 33, width: 735, height: 923)), "half of a split screen")

        let was = blocked
        defer { blocked = was }
        let edge = P(x: s.frame.minX, y: s.frame.midY)
        blocked = { _ in true }
        track(edge, 0, s)
        track(edge, 0.2, s)
        precondition(!panel.isVisible)
        blocked = { _ in false }
        track(edge, 0.3, s)
        precondition(panel.isVisible)
        hide()
    }

    func checkDragging(_ s: NSScreen) {
        precondition(prefs.object(forKey: "dockApps") == nil)
        defer {
            hide()
            prefs.removeObject(forKey: "dockApps")
            reload()
        }
        func app(_ name: String) -> String { "/System/Applications/" + name + ".app" }
        func names() -> [String] {
            DockApps.shown.map { (($0 as NSString).lastPathComponent as NSString).deletingPathExtension }
        }
        prefs.set([app("Notes"), app("Calendar"), app("Reminders")], forKey: "dockApps")
        let edge = P(x: s.frame.minX, y: s.visibleFrame.midY)
        track(edge, 0, s)
        track(edge, 0.2, s)
        let root = panel.contentView!
        let whole = panel.frame
        precondition(buttons.count == 5 && whole.height == 284)
        func at(_ index: CGFloat) -> P { P(x: 34, y: panel.frame.height - 10 - 52 * index) }

        // An app from Finder opens room for itself and leaves nothing behind when it goes on.
        let photos = SampleDrag([URL(fileURLWithPath: app("Photos")) as NSURL])
        photos.draggingLocation = at(2)
        precondition(root.draggingEntered(photos) == .link && gap?.place == 1)
        precondition(panel.frame.height == 336 && abs(panel.frame.midY - whole.midY) <= 1)
        let shape = DockShape(6)
        precondition(buttons.map(\.frame) == [0, 1, 3, 4, 5].map(shape.icon))
        root.draggingExited(photos)
        precondition(gap == nil && panel.frame == whole && names() == ["Notes", "Calendar", "Reminders"])
        photos.draggingLocation = at(2)
        _ = root.draggingUpdated(photos)
        precondition(root.performDragOperation(photos))
        precondition(names() == ["Notes", "Photos", "Calendar", "Reminders"] && buttons.count == 6)

        // Not twice, not a document, and never before Finder or behind Downloads.
        precondition(root.draggingEntered(SampleDrag([URL(fileURLWithPath: app("Photos")) as NSURL])) == [])
        precondition(root.draggingEntered(SampleDrag([URL(fileURLWithPath: "/etc/hosts") as NSURL])) == [])
        for (y, place) in [(panel.frame.height, 0), (CGFloat(0), 4)] {
            let clock = SampleDrag([URL(fileURLWithPath: app("Clock")) as NSURL])
            clock.draggingLocation = P(x: 34, y: y)
            _ = root.draggingEntered(clock)
            precondition(gap?.place == place)
            root.draggingExited(clock)
        }

        // Along the Dock.
        begin(app("Reminders"))
        precondition(gap?.place == 3 && panel.frame.height == 336 && buttons[4].isHidden)
        let item = NSPasteboardItem()
        item.setString(app("Reminders"), forType: .init("org.deskkitty.dock-app"))
        let own = SampleDrag([item])
        own.draggingLocation = at(1)
        precondition(root.draggingUpdated(own) == .move && gap?.place == 0)
        precondition(root.performDragOperation(own) && lifted == nil)
        precondition(names() == ["Reminders", "Notes", "Photos", "Calendar"])
        precondition(buttons.allSatisfy { !$0.isHidden })

        // A little beside the Dock it comes back. Far away it is taken out, but not after Esc.
        let beside = P(x: panel.frame.maxX + 20, y: panel.frame.midY)
        let away = P(x: panel.frame.maxX + 200, y: panel.frame.midY)
        let before = panel.frame
        begin(app("Photos"))
        precondition(!carry(beside) && gap?.place == 2)
        release(beside, cancelled: false)
        precondition(names().count == 4 && panel.frame == before && lifted == nil)
        begin(app("Photos"))
        precondition(carry(away) && gap == nil && panel.frame.height == 284)
        track(away, 100, s)
        precondition(panel.isVisible)
        release(away, cancelled: true)
        precondition(names().count == 4 && panel.frame == before)
        begin(app("Photos"))
        release(away, cancelled: false)
        precondition(names() == ["Reminders", "Notes", "Calendar"] && buttons.count == 5)

        // The menu of an icon does the same without dragging.
        precondition(buttons[0].menu!.items.map(\.title) == ["열기", "", "앱 추가…"])
        (buttons[1].menu!.item(withTitle: "보조 Dock에서 제거") as! Choice).performChoice()
        precondition(names() == ["Notes", "Calendar"] && buttons.count == 4)

        // An app that is missing for the moment keeps its place.
        prefs.set([app("Notes"), "/Applications/Not here.app", app("Calendar")], forKey: "dockApps")
        reload()
        DockApps.insert([app("Photos")], at: 1)
        precondition(names() == ["Notes", "Photos", "Calendar"])
        precondition(prefs.stringArray(forKey: "dockApps")!.contains("/Applications/Not here.app"))

        // Full.
        let many = [
            "Notes", "Calendar", "Reminders", "Photos", "Clock", "Maps", "Music", "Podcasts", "Weather",
            "Stocks",
        ]
        prefs.set(many.map(app), forKey: "dockApps")
        precondition(DockApps.shown.count == DockApps.limit)
        reload()
        precondition(s.visibleFrame.contains(panel.frame))
        let more = SampleDrag([URL(fileURLWithPath: app("Books")) as NSURL])
        precondition(root.draggingEntered(more) == [] && gap == nil)
        root.draggingExited(more)
        let small = DockShape(12, room: 500)
        precondition(small.height <= 500 && small.icon(11).maxY <= small.height - 10)

        // Every step of the motion stays inside, never passes its goal and can turn around.
        prefs.set([app("Notes"), app("Calendar"), app("Reminders")], forKey: "dockApps")
        reload()
        slow = true
        photos.draggingLocation = at(2)
        _ = root.draggingEntered(photos)
        if !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            var y = buttons[2].frame.minY
            let start = y
            for i in 0..<60 {
                step(1.0 / 120)
                precondition(buttons[2].frame.minY >= y && buttons[2].frame.minY <= buttons[2].goal.minY)
                y = buttons[2].frame.minY
                if i == 5 { precondition(y > start + 8 && y < start + 50) }
                precondition(
                    panel.frame.height >= 284
                        && panel.contentView!.bounds.contains(buttons[2].superview!.frame))
            }
            precondition(y == buttons[2].goal.minY && panel.frame.height == 336)
            root.draggingExited(photos)
            step(1.0 / 60)
            precondition(buttons[2].frame.minY < y)
            settle()
            precondition(panel.frame == whole)
        }
        root.draggingExited(photos)
        slow = false
        print("PASS side Dock: apps in, along and out, menu, full Dock and motion")
    }
}
