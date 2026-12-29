import Cocoa

/// Pictures of the widgets, made with their real drawing code and invented data.
/// They never show the reminders, folders or terminal output of the user.
enum WidgetPreview {
    #if DESKKITTY_TESTS
        static var covers: (R, CGFloat) -> Bool = { _, _ in false }
    #endif

    static func glass(_ r: R, radius: CGFloat) {
        #if DESKKITTY_TESTS
            if covers(r, radius) { return }
        #endif
        let ctx = NSGraphicsContext.current!.cgContext
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -5), blur: 16, color: color(0x0e1b2e, 0.25).cgColor)
        pill(r, radius, color(0x0e1d35, 0.58), color(0xffffff, 0.2), 0.8)
        ctx.restoreGState()
    }

    private static func moved(_ x: CGFloat, _ y: CGFloat, _ draw: () -> Void) {
        let ctx = NSGraphicsContext.current!.cgContext
        ctx.saveGState()
        ctx.translateBy(x: x, y: y)
        draw()
        ctx.restoreGState()
    }

    static func tile(_ view: TileContent, in rect: R) {
        view.frame.size = rect.insetBy(dx: -8, dy: -4).size
        moved(rect.minX - 8, rect.minY - 4) {
            glass(view.tileRect, radius: cardRadius)
            view.draw(view.bounds)
        }
    }

    static func clock(_ frame: R) {
        moved(frame.minX, frame.minY) {
            let ctx = NSGraphicsContext.current!.cgContext
            ctx.scaleBy(x: frame.width / 418, y: frame.height / 216)
            for (i, value) in ["09", "41"].enumerated() {
                let x = CGFloat(i) * 218
                glass(R(x: x, y: 0, width: 200, height: 216), radius: flipRadius)
                for top in [true, false] {
                    ctx.draw(face(value, top: top), in: R(x: x, y: top ? 108 : 0, width: 200, height: 108))
                }
            }
        }
    }

    static func focus(in rect: R) {
        let view = FocusView()
        view.frame.size = rect.insetBy(dx: -8, dy: -4).size
        view.layoutSubtreeIfNeeded()
        moved(rect.minX - 8, rect.minY - 4) {
            glass(view.tile, radius: cardRadius)
            view.draw(view.bounds)
            for button in view.subviews {
                moved(button.frame.minX, button.frame.minY) { button.draw(button.bounds) }
            }
        }
    }

    static func todo(in rect: R, day: Date = Date()) {
        let view = TodoCard()
        view.frame.size = rect.insetBy(dx: -8, dy: -4).size
        view.day = day
        view.list = sampleTodo()
        view.list.removeGroup(view.list.groups[2].id)
        moved(rect.minX - 8, rect.minY - 4) {
            glass(view.tile, radius: cardRadius)
            view.draw(view.bounds)
        }
    }

    /// The strip reads the global list synchronously. Only these names are drawn.
    static func folders(_ names: [String], in rect: R) {
        let original = entries
        defer { entries = original }
        entries = names.map {
            ShelfEntry(url: URL(fileURLWithPath: "/example").appendingPathComponent($0))
        }
        moved(rect.minX, rect.minY) {
            glass(R(origin: .zero, size: rect.size), radius: cardRadius)
            stripPanel(rect.width)
        }
    }

    static func terminal(in rect: R) {
        let contents = DeskConsole.exampleImage(size: rect.size)
        glass(rect, radius: cardRadius)
        NSGraphicsContext.current!.cgContext.draw(contents, in: rect)
    }

    static func reminders(_ count: Int) -> TileContent {
        let tile = TileContent(2)
        tile.lines = Array(sampleReminders.prefix(count))
        tile.count = tile.lines.count
        return tile
    }

    static func weather() -> TileContent {
        let tile = TileContent(0)
        tile.weather = Conditions(
            current: .init(temperature: 21, code: 1, isDay: 1), daily: .init(highs: [24], lows: [14]))
        return tile
    }

    /// One widget in the middle of a transparent picture.
    static func image(_ key: Piece, size: NSSize) -> NSImage {
        let natural: NSSize
        switch key {
        case .clock: natural = NSSize(width: 330, height: 171)
        case .weather: natural = NSSize(width: 212, height: 106)
        case .calendar: natural = NSSize(width: 304, height: 80)
        case .reminders: natural = NSSize(width: 250, height: 152)
        case .garden: natural = NSSize(width: 300, height: 136)
        case .monitor: natural = NSSize(width: 270, height: 134)
        case .shelf: natural = NSSize(width: 300, height: 96)
        case .focus: natural = NSSize(width: 280, height: 90)
        case .today: natural = NSSize(width: 230, height: 198)
        case .terminal, .terminal2, .terminal3, .terminal4: natural = NSSize(width: 320, height: 160)
        }
        let picture = bitmap(size) {
            let scale = min(1, size.width / natural.width, size.height / natural.height)
            let ctx = NSGraphicsContext.current!.cgContext
            ctx.translateBy(x: size.width / 2, y: size.height / 2)
            ctx.scaleBy(x: scale, y: scale)
            let rect = R(
                x: -natural.width / 2, y: -natural.height / 2, width: natural.width, height: natural.height)
            switch key {
            case .clock: clock(rect)
            case .weather: tile(weather(), in: rect)
            case .calendar: tile(TileContent(1), in: rect)
            case .reminders: tile(reminders(5), in: rect)
            case .garden: tile(sampleActivity(), in: rect)
            case .monitor: tile(sampleMonitor(), in: rect)
            case .shelf: folders(["여행 사진", "드로잉", "독서 노트"], in: rect)
            case .focus: focus(in: rect)
            case .today: todo(in: rect)
            case .terminal, .terminal2, .terminal3, .terminal4: terminal(in: rect)
            }
        }
        return NSImage(cgImage: picture, size: size)
    }
}

let sampleReminders = [
    "도서관에 책 반납하기", "작은 화분에 물 주기", "자전거 타이어 점검", "전시회 입장권 예매",
    "새 원두 주문하기", "산책 코스 찾아보기", "주말 요리 재료 준비", "필름 현상 맡기기", "드로잉 수업 신청",
    "여행 사진 정리하기", "빵 반죽 냉장 보관", "읽고 싶은 책 목록 만들기",
]

func sampleTodo() -> TodoList {
    var list = TodoList()
    let study = list.addGroup("학교 공부")
    let plants = list.addGroup("식물 관찰")
    list.addGroup("수영")
    list.add("과학사 책 읽기", to: study)
    list.add("발표 자료 만들기", to: study)
    let moss = list.add("이끼 사진 정리", to: plants)!
    list.add("관찰 일지 쓰기", to: plants)
    list.toggle(moss)
    return list
}

func sampleMonitor() -> TileContent {
    let monitor = TileContent(4)
    monitor.stats.cpu = 24
    monitor.stats.memory = 57
    monitor.stats.pressure = .normal
    monitor.stats.disk = 40
    return monitor
}

func sampleActivity() -> TileContent {
    let activity = TileContent(3)
    var garden = Garden()
    let calendar = Calendar(identifier: .gregorian)
    for n in 0..<371 {
        let date = calendar.date(byAdding: .day, value: -n, to: Date())!
        let level = n == 0 ? 4 : (n * 19 + n / 5 + n * n / 33) % 5
        garden.days[ymd(date)] = Garden.Cell(level: level, count: level * 3)
    }
    activity.garden = garden
    return activity
}
