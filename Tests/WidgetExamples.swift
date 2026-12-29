import Cocoa

/// Offscreen fixtures only. Never enumerate windows or render an existing desktop view.
enum WidgetExamples {
    static func render() throws {
        precondition(testing && Profile.city == nil && Profile.login.isEmpty)
        WidgetPreview.covers = GlassShot.covers
        let calendar = TileContent(1)
        calendar.day = Calendar(identifier: .gregorian).date(
            from: DateComponents(year: 2025, month: 4, day: 16, hour: 12))!
        try scene("smart-layout", height: 348, colors: [0x182c47, 0x387272, 0x9bb79b]) {
            let before: Geometry = [
                .clock: R(x: 36, y: 161, width: 248, height: 128),
                .calendar: R(x: 36, y: 77, width: 348, height: 68),
            ]
            let target = R(x: 36, y: 109, width: 348, height: 180)
            let after = SmartLayout.push(
                .clock, to: target, base: before, area: R(x: 0, y: 0, width: 824, height: 348))!
            precondition(after[.calendar]?.maxY == target.minY - 16)
            for (example, dx, title) in [(before, 0.0, "크기 변경 전"), (after, 404.0, "시계를 키운 후")] {
                caption(title, x: 36 + dx, y: 317, size: 15, weight: .semibold)
                WidgetPreview.clock(example[.clock]!.offsetBy(dx: dx, dy: 0))
                WidgetPreview.tile(calendar, in: example[.calendar]!.offsetBy(dx: dx, dy: 0))
            }
            divider(348)
        }

        let reminders = WidgetPreview.reminders(12)
        try scene("reminders", height: 348, colors: [0x232944, 0x5b567f, 0xbc8882]) {
            caption("높이 130pt  ·  5개", x: 36, y: 317, size: 15)
            caption("높이 268pt  ·  12개", x: 440, y: 317, size: 15)
            WidgetPreview.tile(reminders, in: R(x: 36, y: 159, width: 348, height: 130))
            WidgetPreview.tile(reminders, in: R(x: 440, y: 21, width: 348, height: 268))
            divider(348)
        }

        try scene("folders", height: 164, colors: [0x18364d, 0x4d7085, 0x9991b1]) {
            WidgetPreview.folders(
                ["여행 사진", "드로잉", "독서 노트", "레시피", "보관함"], in: R(x: 36, y: 34, width: 752, height: 96))
        }
        try gallery(calendar: calendar)
    }

    private static func scene(
        _ name: String, width: CGFloat = 824, height: CGFloat, colors: [Int], draw: () -> Void
    ) throws {
        let area = R(x: 0, y: 0, width: width, height: height)
        let image = GlassShot.picture(area.size, ground: { GlassShot.hills(colors, in: area) }, draw: draw)
        let data = NSBitmapImageRep(cgImage: image).representation(
            using: .jpeg, properties: [.compressionFactor: 0.93])!
        try data.write(to: URL(fileURLWithPath: name + ".jpg"))
    }

    private static func divider(_ height: CGFloat) {
        pill(R(x: 411.5, y: 24, width: 1, height: height - 48), 0.5, color(0xffffff, 0.21))
    }
}

extension WidgetExamples {
    private static func gallery(calendar: TileContent) throws {
        precondition(testing && prefs.object(forKey: "dockApps") == nil)
        prefs.set("서울", forKey: "weatherCity")
        prefs.set(["/Applications/Safari.app", "/System/Applications/Notes.app"], forKey: "dockApps")
        defer {
            prefs.removeObject(forKey: "weatherCity")
            prefs.removeObject(forKey: "dockApps")
        }
        try FileManager.default.createDirectory(atPath: "widgets", withIntermediateDirectories: true)
        func center(_ w: CGFloat, _ h: CGFloat) -> R {
            R(x: (360 - w) / 2, y: (216 - h) / 2, width: w, height: h)
        }
        var cards: [(String, String)] = []
        func card(_ name: String, _ label: String, _ colors: [Int], _ draw: () -> Void) throws {
            cards.append((name, label))
            try scene("widgets/" + name, width: 360, height: 216, colors: colors, draw: draw)
        }
        let sea = [0x162f49, 0x387272, 0x9bb79b]
        let sky = [0x203650, 0x4d7085, 0xa19bc2]
        let dusk = [0x232944, 0x5b567f, 0xbc8882]
        try card("clock", "플립 시계", sea) { WidgetPreview.clock(center(312, 162)) }
        try card("calendar", "달력", sky) { WidgetPreview.tile(calendar, in: center(324, 90)) }
        try card("weather", "날씨", dusk) { WidgetPreview.tile(WidgetPreview.weather(), in: center(260, 130)) }
        try card("reminders", "미리 알림", dusk) {
            WidgetPreview.tile(WidgetPreview.reminders(6), in: center(284, 162))
        }
        try card("github", "GitHub 잔디", sea) { WidgetPreview.tile(sampleActivity(), in: center(320, 138)) }
        try card("monitor", "시스템 모니터", sky) { WidgetPreview.tile(sampleMonitor(), in: center(306, 144)) }
        try card("folders", "폴더 보관함", sky) {
            WidgetPreview.folders(["여행 사진", "드로잉", "독서 노트"], in: R(x: 20, y: 60, width: 320, height: 96))
        }
        try card("terminal", "터미널", dusk) { WidgetPreview.terminal(in: center(328, 176)) }
        try card("focus", "포모도로", sky) { WidgetPreview.focus(in: center(312, 99)) }
        try card("todo", "To do list", dusk) {
            WidgetPreview.todo(in: center(240, 198), day: calendar.day)
        }
        let dock = SideDock()
        try card("dock", "보조 Dock", sea) {
            WidgetPreview.clock(R(x: 101, y: 48, width: 232, height: 120))
            let ctx = NSGraphicsContext.current!.cgContext
            let scale = 196 / dock.height
            ctx.translateBy(x: 12, y: 10)
            ctx.scaleBy(x: scale, y: scale)
            GlassShot.large = true
            WidgetPreview.glass(R(x: 0, y: 0, width: 68, height: dock.height), radius: cardRadius)
            GlassShot.large = false
            pill(R(x: 11, y: 65, width: 46, height: 1), 0.5, color(0xffffff, 0.24))
            // Use the stock Downloads artwork even if the local folder has a custom icon.
            let stock =
                "/System/Library/CoreServices/CoreTypes.bundle/Contents/Resources/DownloadsFolder.icns"
            for (index, button) in dock.buttons.enumerated() {
                let icon = index == dock.buttons.count - 1 ? NSImage(contentsOfFile: stock) : button.image
                var place = dock.frame(index, false)
                place.origin.y = dock.height - place.maxY
                icon?.draw(in: place)
            }
        }
        try contactSheet(cards)
    }

    private static func contactSheet(_ cards: [(String, String)]) throws {
        precondition(cards.count == 11)
        let size = NSSize(width: 1152, height: 1120)
        let images = try cards.map { name, title in
            let data = try Data(contentsOf: URL(fileURLWithPath: "widgets/" + name + ".jpg"))
            return (NSBitmapImageRep(data: data)!.cgImage!, title)
        }
        let image = bitmap(size) {
            let ctx = NSGraphicsContext.current!.cgContext
            color(0x121923).setFill()
            R(origin: .zero, size: size).fill()
            for (i, card) in images.enumerated() {
                // Two pictures are centered under the first nine.
                let x = 24 + (i < 9 ? CGFloat(i % 3) : CGFloat(i) - 8.5) * 372
                let y = CGFloat(880 - (i / 3) * 274)
                let rect = R(x: x, y: y, width: 360, height: 216)
                ctx.saveGState()
                NSBezierPath(roundedRect: rect, xRadius: 13, yRadius: 13).addClip()
                ctx.draw(card.0, in: rect)
                ctx.restoreGState()
                let title = NSAttributedString(
                    string: card.1,
                    attributes: [
                        .foregroundColor: NSColor.white,
                        .font: NSFont.systemFont(ofSize: 17, weight: .semibold),
                    ])
                title.draw(at: NSPoint(x: rect.midX - title.size().width / 2, y: y - 34))
            }
        }
        let data = NSBitmapImageRep(cgImage: image).representation(
            using: .jpeg, properties: [.compressionFactor: 0.9])!
        try data.write(to: URL(fileURLWithPath: "widget-gallery.jpg"))
    }
}
