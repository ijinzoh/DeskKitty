import Cocoa

extension DeskApp {
    func check() {
        func precondition(_ ok: Bool, line: Int = #line) {
            if !ok {
                print("Check failed at line", line)
                exit(4)
            }
        }
        checkQuickMenu()
        ReminderList.check()
        let s = NSScreen.screens[0]
        let p = P(x: NSScreen.screens[0].frame.minX, y: NSScreen.screens[0].frame.midY)
        precondition(dock.buttons.count >= 2)
        precondition(s.visibleFrame.contains(timeWidget.frame))
        precondition(s.visibleFrame.contains(shelf.panel.frame))
        let free = s.visibleFrame.maxX - shelf.panel.frame.maxX
        precondition(free >= 180)
        let probe = shelf.clamped(P(x: s.visibleFrame.maxX, y: s.visibleFrame.maxY), s.visibleFrame)
        precondition(probe.x + shelf.panel.frame.width <= s.visibleFrame.maxX - 180)
        if shelf.horizontal {
            if shelf.aboveDock {
                if shelf.bottomLeft {
                    precondition(shelf.panel.frame.minX == s.visibleFrame.minX + 32)
                } else {
                    precondition(abs(s.visibleFrame.midX - shelf.panel.frame.midX) <= 0.5)
                }
                precondition(shelf.panel.frame.minY - s.visibleFrame.minY == 29)
            } else {
                let bottom =
                    cornerGrid && cardsOn
                    ? compact.windows.map { $0.frame.minY }.min()! - 4 : timeWidget.frame.minY
                precondition(bottom - shelf.panel.frame.maxY == 13)
            }
            precondition(shelf.face.handle.isEmpty)
            for i in entries.indices {
                let rect = folderCell(i, shelf.face.bounds.width)
                let target = shelf.face.removeTarget(i)
                precondition(rect.contains(target) && !target.contains(P(x: rect.midX, y: rect.midY)))
                precondition(shelf.face.rowAt(P(x: rect.midX, y: rect.midY)) == i)
                precondition(
                    (entries[i].name as NSString).size(withAttributes: [
                        .font: NSFont.systemFont(ofSize: 12, weight: .semibold)
                    ]).width <= rect.width - 2)
            }
        } else {
            precondition(shelf.face.handle.contains(P(x: 54, y: shelfHeight - 27)))
        }
        print("Finder column", free, "points. Clock to shelf", timeWidget.frame.minY - shelf.panel.frame.maxY)
        precondition(!shelf.panel.frame.intersects(timeWidget.frame))
        precondition(compact.windows.allSatisfy { !$0.frame.intersects(shelf.panel.frame) })
        precondition(entries.isEmpty)
        precondition(!prefs.bool(forKey: "hideOriginals") && prefs.integer(forKey: "reminderDisplay") == 0)
        precondition(Profile.login.isEmpty && Profile.city == nil)
        precondition(
            Profile.validLogin("octo-cat") && !Profile.validLogin("../test")
                && !Profile.validLogin("test--name"))
        precondition(Profile.cities.allSatisfy { $0.forecast?.host == "api.open-meteo.com" })
        print("PASS private defaults, login validation and forecast URLs")
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try! FileManager.default.createDirectory(at: tmp, withIntermediateDirectories: false)
        precondition(shelf.pin([tmp, tmp]))
        precondition(entries.count == 1 && entries.last?.pin != nil)
        precondition(!shelf.pin([tmp]))
        let renamed = tmp.deletingLastPathComponent().appendingPathComponent(UUID().uuidString)
        try! FileManager.default.moveItem(at: tmp, to: renamed)
        precondition(shortcutsList.resolved.last?.name == renamed.lastPathComponent)
        shelf.unpin(entries.last!.pin!)
        precondition(entries.isEmpty && directory(renamed))
        try! FileManager.default.moveItem(at: renamed, to: tmp)
        print("PASS shortcut add, deduplicate, rename, remove without deleting")
        let plain = URL(fileURLWithPath: tmp.path)
        precondition((try? plain.resourceValues(forKeys: [.isHiddenKey]).isHidden) == false)
        shelf.conceal([tmp])
        precondition(
            (try? URL(fileURLWithPath: tmp.path).resourceValues(forKeys: [.isHiddenKey]).isHidden) == true)
        shelf.restore([tmp])
        let restored = URL(fileURLWithPath: tmp.path)
        precondition((try? restored.resourceValues(forKeys: [.isHiddenKey]).isHidden) == false)
        let item = tmp.appendingPathComponent("무제 폴더")
        let child = item.appendingPathComponent("안쪽 폴더")
        let renamedItem = tmp.appendingPathComponent("새 이름")
        try! FileManager.default.createDirectory(at: child, withIntermediateDirectories: true)
        func hidden(_ url: URL) -> Bool {
            (try? URL(fileURLWithPath: url.path).resourceValues(forKeys: [.isHiddenKey]).isHidden) == true
        }
        shelf.pin([item, child])
        shelf.syncIcons(shortcutsList.resolved.map { $0.url }, root: tmp)
        precondition(hidden(item) && !hidden(child))
        try! FileManager.default.moveItem(at: item, to: renamedItem)
        shelf.syncIcons(shortcutsList.resolved.map { $0.url }, root: tmp)
        precondition(hidden(renamedItem))
        shelf.unpin(shortcutsList.records[0].id)
        shelf.syncIcons(shortcutsList.resolved.map { $0.url }, root: tmp)
        precondition(!hidden(renamedItem) && directory(renamedItem))
        shelf.unpin(shortcutsList.records[0].id)
        shelf.syncIcons([renamedItem], root: tmp)
        precondition(hidden(renamedItem))
        shelf.syncIcons([], root: tmp)
        precondition(!hidden(renamedItem) && shelf.saved.isEmpty && shelf.access.isEmpty)
        print("PASS pinned icon hide, nested folder unaffected, rename, unpin, exit")
        try! shelf.testFolderActions(tmp)
        let notes = tmp.appendingPathComponent("notes")
        let firstNote = try! BugNotes.create(in: notes)
        let secondNote = try! BugNotes.create(in: notes)
        let text = try! String(contentsOf: firstNote, encoding: .utf8)
        precondition(firstNote != secondNote && text.contains("DeskKitty") && text.contains("어떤 문제가"))
        precondition(!text.contains(NSHomeDirectory()) && !text.contains("무제 폴더"))
        print("PASS local bug note, no overwrites or user paths")
        try! FileManager.default.removeItem(at: tmp)
        compact.cards[2].count = 8
        compact.cards[2].lines = Array(
            ["긴 제목이 끝에서 자연스럽게 줄어드는지 확인", "장보기", "주간 회의 준비", "책 반납", "다섯 번째 할 일"].prefix(
                prefs.integer(forKey: "reminderDisplay")))
        compact.cards[2].needsDisplay = true
        if cornerGrid {
            let weather = compact.windows[0].frame
            let calendar = compact.windows[1].frame
            let reminders = compact.windows[2].frame
            precondition(calendar.maxX == weather.minX && calendar.midY == weather.midY)
            precondition(weather.maxY < min(timeWidget.frame.minY, reminders.minY))

            precondition(
                reminders.maxY == timeWidget.frame.maxY + 4 && calendar.minX == timeWidget.frame.minX - 8)
            // The weather is as wide as the space up to the end of the clock.
            let sky = compact.cards[0].tileRect.size
            precondition(sky.height == CardLayout.size(0).height && sky.width >= CardLayout.size(0).width)
            precondition(
                weather.maxX - 8 == timeWidget.frame.maxX || sky.width == 240
                    || sky.width == CardLayout.size(0).width)
            for i in 1..<3 {
                precondition(compact.cards[i].tileRect.size == CardLayout.size(i))
            }
            precondition(compact.cards[2].kind == 2 && compact.cards[0].kind == 0)
        }
        for panel in compact.windows {
            if !cornerGrid {
                precondition(
                    panel.frame.width == 180
                        && panel.frame.height == (panel === compact.windows[2] ? reminderPanelHeight : 90))
            }
            precondition(compact.windows.allSatisfy { $0 === panel || !$0.frame.intersects(panel.frame) })
            precondition(!panel.frame.intersects(timeWidget.frame) && s.visibleFrame.contains(panel.frame))
            print(panel.title, panel.frame)
        }
        for appName in tileApps {
            precondition(FileManager.default.fileExists(atPath: "/System/Applications/" + appName + ".app"))
        }
        dock.track(p, 0, s)
        precondition(!dock.panel.isVisible)
        dock.track(p, 0.2, s)
        precondition(dock.panel.isVisible)
        precondition(dock.buttons.count == DockApps.shown.count + 2 && dock.panel.frame.height == dock.height)
        precondition(s.visibleFrame.contains(dock.panel.frame))
        for (i, b) in dock.buttons.enumerated() {
            let pt = b.convert(P(x: b.bounds.midX, y: b.bounds.midY), to: nil)
            dock.track(dock.panel.convertPoint(toScreen: pt), 0.25, s)
            precondition(dock.hover == i && b.tag == i && b.image != nil && b.action != nil)
            precondition(dock.panel.contentView!.bounds.contains(b.frame))
            print(
                b.toolTip!, Int(pt.y), Bundle(path: b.path)?.bundleIdentifier ?? "folder"
            )
        }
        dock.track(P(x: p.x + 200, y: p.y), 2, s)
        precondition(!dock.panel.isVisible)
        dock.checkFullScreen(s)
        dock.checkDragging(s)
        let first = status.button!.image
        precondition(first != nil)
        let panels = Piece.allCases.filter(editor.shown).map { editor.frame($0) }
        for key in [Piece.garden, .monitor, .terminal, .focus, .today] {
            let r = editor.frame(key)
            precondition(s.visibleFrame.contains(r) && panels.filter { $0.intersects(r) }.count == 1)
            print(key.label, r)
        }
        let response =
            #"{"current":{"temperature_2m":15.0,"weather_code":0,"is_day":1},"daily":{"temperature_2m_max":[19.4],"temperature_2m_min":[8.7]}}"#
        let forecast = try? JSONDecoder().decode(Conditions.self, from: Data(response.utf8))
        precondition(forecast?.current.temperature == 15 && forecast?.daily.highs.first == 19.4)
        testGarden()
        testGardenHead()
        testWallpaperLight()
        testMemoryPressure()
        insights.checkMonitorTips()
        try! renderPreview()
        try! WidgetExamples.render()
        editor.runChecks()
        console.checkConsole()
        checkTerminals()
        FocusSession.check()
        focus.view.checkControls()
        todo.check()
        checkPress()
        clock.minute.show(clock.minute.value == "00" ? "59" : "00", animate: false)
        clock.update()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.65) { [self] in
            refresh()
            let m = insights.monitor.stats
            print("Usage", m.cpu as Any, m.memory as Any, m.disk as Any)
            precondition([m.cpu, m.memory, m.disk].allSatisfy { ($0 ?? -1) >= 0 && ($0 ?? 101) <= 100 })
            precondition(status.button!.image === first)
            print("PASS", timeWidget.frame, status.button!.window?.frame ?? .zero)
            exit(0)
        }
    }
}

extension DeskApp {
    /// The light is there only with the pointer, and a pressed card comes back to its own size.
    func checkPress() {
        guard CardGlass.liquid, !CardGlass.calm, let window = compact.windows.first,
            let base = window.contentView
        else {
            print("SKIP a pressed card: older system or reduced motion")
            return
        }
        CardGlass.press(window, true)
        precondition(abs(base.layer!.sublayerTransform.m11 - 0.965) < 0.001)
        CardGlass.press(window, false)
        precondition(CATransform3DIsIdentity(base.layer!.sublayerTransform))
        print("PASS a pressed card")
    }
}

/// A card follows the setting at once and goes back to what it was.
private func checkContrast() {
    defer { CardGlass.askedContrast = nil }
    let window = NSWindow(
        contentRect: R(x: 0, y: 0, width: 200, height: 100), styleMask: .borderless, backing: .buffered,
        defer: true)
    window.isReleasedWhenClosed = false
    let card = CardGlass()
    CardGlass.askedContrast = false
    window.contentView!.addSubview(card)
    card.shape(R(x: 0, y: 0, width: 200, height: 100))
    let usual = card.density
    for (asked, firm) in [(true, true), (false, false)] {
        CardGlass.askedContrast = asked
        NSWorkspace.shared.notificationCenter.post(
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: NSWorkspace.shared)
        precondition(firm ? card.density > usual : card.density == usual)
    }
    print("PASS increased contrast", usual)
}

/// The account in the title of the graph never runs into the count beside it.
func testGardenHead() {
    precondition(GardenHead("", caption: "12 contributions", short: "12 today", width: 268).name == "GitHub")
    precondition(
        GardenHead("octocat", caption: "12 contributions", short: "12 today", width: 268).name == "octocat")
    for owner in ["", "octocat", String(repeating: "m", count: 39)] {
        for width in [CGFloat(196), 244, 300, 420] {
            for (caption, short) in [
                ("1,234 contributions", "1,234 today"), ("Cached activity", "Cached"), ("", ""),
            ] {
                let head = GardenHead(owner, caption: caption, short: short, width: width)
                let used =
                    GardenHead.width(head.name, head.nameSize, .bold)
                    + GardenHead.width(head.caption, head.captionSize, .semibold)
                precondition(
                    used + (caption.isEmpty ? 0 : 10) <= width - 51
                        && (caption.isEmpty || head.captionSize >= 9))
            }
        }
    }
    print("PASS account and count above the graph")
}

/// White text stays readable on a bright wallpaper, and a dark one stays clear.
func testWallpaperLight() {
    // The left half is black and the right half white.
    let copy = Wallpaper.Copy(
        gray: (0..<96 * 60).map { $0 % 96 < 48 ? 0 : 255 }, width: 96, height: 60)
    let screen = R(x: 100, y: 0, width: 960, height: 600)
    precondition(Wallpaper.light(copy, R(x: 120, y: 20, width: 200, height: 100), on: screen) == 0)
    precondition(Wallpaper.light(copy, R(x: 800, y: 20, width: 200, height: 100), on: screen) == 1)
    precondition(Wallpaper.light(copy, R(x: 500, y: 20, width: 200, height: 100), on: screen) == 1)
    precondition(Wallpaper.light(copy, R(x: 1050, y: 590, width: 400, height: 400), on: screen) == 1)
    precondition(Wallpaper.light(copy, R(x: 5000, y: -5000, width: 0, height: 0), on: screen) == 1)
    precondition(CardGlass.cover(0.3, 0.57) == 0.08 && CardGlass.cover(1, 0.57) > 0.33)
    precondition(CardGlass.cover(nil, 0.57) == 0.2 && CardGlass.cover(1, 1) <= 0.75)
    // A small bright spot only counts for those who asked macOS for more contrast.
    let spot = R(x: 420, y: 20, width: 170, height: 100)
    precondition(Wallpaper.light(copy, spot, on: screen) == 0)
    precondition(Wallpaper.light(copy, spot, on: screen, peak: true) == 1)
    for light in stride(from: 0.1, through: 1.0, by: 0.1) {
        let left = pow((light * (1 - CardGlass.firmCover(light)) + 0.055) / 1.055, 2.4)
        precondition(1.05 / (left + 0.05) >= 4.5)
    }
    precondition(CardGlass.firmCover(nil) == CardGlass.firmCover(1) && CardGlass.firmCover(0.3) == 0)
    checkContrast()
    print("PASS brightness of the wallpaper")
}
