// README의 그림을 같은 크기의 카드로 만듭니다. 저장소 폴더에서 실행합니다.
//   swift Scripts/readme-cards.swift          README, Windows 안내와 설치 가이드
//   swift Scripts/readme-cards.swift notes    릴리스 노트. 그림은 각 버전의 태그에서 꺼냅니다.
import AppKit

struct Card {
    let file: String
    let source: String
    let title: String
    let detail: String
    /// 원본에서 쓸 부분(왼쪽 위 기준 픽셀). 없으면 전체를 씁니다.
    var crop: CGRect?
}

let widgets = [
    Card(file: "clock", source: "docs/widgets/clock.jpg", title: "플립 시계", detail: "멀리서도 잘 보이는 큰 시계"),
    Card(file: "calendar", source: "docs/widgets/calendar.jpg", title: "달력", detail: "오늘 날짜와 이번 주"),
    Card(file: "weather", source: "docs/widgets/weather.jpg", title: "날씨", detail: "고른 도시의 지금 날씨"),
    Card(file: "reminders", source: "docs/widgets/reminders.jpg", title: "미리 알림", detail: "남은 할 일 목록"),
    Card(file: "todo", source: "docs/widgets/todo.jpg", title: "To do list", detail: "고양이를 눌러 체크하는 할 일"),
    Card(file: "focus", source: "docs/widgets/focus.jpg", title: "포모도로", detail: "25분 집중하고 5분 쉬는 타이머"),
    Card(file: "folders", source: "docs/widgets/folders.jpg", title: "폴더 보관함", detail: "자주 여는 폴더를 한곳에"),
    Card(file: "monitor", source: "docs/widgets/monitor.jpg", title: "시스템 모니터", detail: "CPU, 메모리, 저장 공간"),
    Card(file: "github", source: "docs/widgets/github.jpg", title: "GitHub 잔디", detail: "개발자를 위한 기여 기록"),
    Card(file: "terminal", source: "docs/widgets/terminal.jpg", title: "터미널", detail: "바탕화면에서 바로 명령 실행"),
    Card(file: "dock", source: "docs/widgets/dock.jpg", title: "보조 Dock", detail: "화면 왼쪽 끝에서 열리는 앱"),
    Card(
        file: "add", source: "docs/widget-add.jpg", title: "위젯 추가", detail: "필요한 것만 골라 넣기",
        crop: CGRect(x: 96, y: 326, width: 889, height: 533)),
]

let windows = [
    Card(
        file: "windows-dock", source: "windows/docs/dock.jpg", title: "Dock",
        detail: "작업 표시줄에 고정한 앱이 같은 순서로 나옵니다"),
    Card(
        file: "windows-top-bar", source: "windows/docs/top-bar.jpg", title: "상단 바와 제어 센터",
        detail: "와이파이, 블루투스, 음악을 한곳에서 다룹니다",
        crop: CGRect(x: 0, y: 0, width: 620, height: 600)),
    Card(
        file: "windows-search", source: "windows/docs/search.jpg", title: "검색",
        detail: "Alt + Space로 앱과 파일을 찾습니다"),
    Card(
        file: "windows-preview", source: "windows/docs/preview.jpg", title: "파일 미리보기",
        detail: "스페이스바로 사진, PDF와 글을 크게 봅니다"),
]

/// Windows 안내의 위젯 카드. 모음 그림에서 한 칸씩 잘라 씁니다.
let windowsWidgets = [
    ("clock", "플립 시계", "멀리서도 잘 보이는 큰 시계"),
    ("calendar", "달력", "오늘 날짜와 이번 주"),
    ("weather", "날씨", "고른 도시의 지금 날씨"),
    ("reminders", "일정", "남은 할 일과 날짜"),
    ("github", "GitHub 잔디", "개발자를 위한 기여 기록"),
    ("monitor", "시스템 모니터", "CPU, 메모리, 저장 공간"),
    ("folders", "폴더 보관함", "자주 여는 폴더를 한곳에"),
    ("focus", "포모도로", "25분 집중하고 5분 쉬는 타이머"),
    ("todo", "To do list", "고양이를 눌러 체크하는 할 일"),
].enumerated().map { index, item in
    Card(
        file: "windows-widget-" + item.0, source: "windows/docs/widgets.jpg", title: item.1, detail: item.2,
        crop: CGRect(x: 38 + (index % 3) * 630, y: 38 + (index / 3) * 435, width: 584, height: 350))
}

func color(_ hex: Int) -> NSColor {
    NSColor(
        srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
        blue: CGFloat(hex & 255) / 255, alpha: 1)
}

/// "태그:경로"는 그 버전에 들어 있던 파일입니다.
func contents(_ path: String) -> Data? {
    guard path.contains(":") else { return FileManager.default.contents(atPath: path) }
    let git = Process()
    let output = Pipe()
    git.executableURL = URL(fileURLWithPath: "/usr/bin/git")
    git.arguments = ["show", path]
    git.standardOutput = output
    guard (try? git.run()) != nil else { return nil }
    let data = output.fileHandleForReading.readDataToEndOfFile()
    git.waitUntilExit()
    return git.terminationStatus == 0 ? data : nil
}

func load(_ path: String, _ crop: CGRect?) -> NSImage {
    guard let data = contents(path),
        let image = NSBitmapImageRep(data: data)?.cgImage,
        let part = crop == nil ? image : image.cropping(to: crop!)
    else { fatalError("그림을 읽지 못했습니다: \(path)") }
    return NSImage(cgImage: part, size: NSSize(width: part.width, height: part.height))
}

func save(_ path: String, _ size: NSSize, _ scale: CGFloat, _ draw: () -> Void) throws {
    let bitmap = NSBitmapImageRep(
        bitmapDataPlanes: nil, pixelsWide: Int(size.width * scale), pixelsHigh: Int(size.height * scale),
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
        bytesPerRow: 0, bitsPerPixel: 0)!
    bitmap.size = size
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
    NSGraphicsContext.current?.imageInterpolation = .high
    draw()
    NSGraphicsContext.restoreGraphicsState()
    try bitmap.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
}

func backdrop(_ area: NSRect) {
    NSGradient(starting: color(0x2C4A6B), ending: color(0x6E86A8))!.draw(in: area, angle: 60)
}

/// 비율을 지켜 가운데에 놓고 모서리와 그림자를 붙입니다.
func framed(_ image: NSImage, in room: NSRect, scale: CGFloat) {
    let ratio = min(room.width / image.size.width, room.height / image.size.height)
    let fit = NSSize(width: image.size.width * ratio, height: image.size.height * ratio)
    let frame = NSRect(
        x: room.midX - fit.width / 2, y: room.midY - fit.height / 2, width: fit.width, height: fit.height)
    let shape = NSBezierPath(roundedRect: frame, xRadius: 8, yRadius: 8)
    NSGraphicsContext.saveGraphicsState()
    let shadow = NSShadow()
    shadow.shadowColor = NSColor.black.withAlphaComponent(0.35)
    shadow.shadowBlurRadius = 14 * scale
    shadow.shadowOffset = NSSize(width: 0, height: -4 * scale)
    shadow.set()
    NSColor.black.setFill()
    shape.fill()
    NSGraphicsContext.restoreGraphicsState()
    NSGraphicsContext.saveGraphicsState()
    shape.addClip()
    image.draw(in: frame)
    NSGraphicsContext.restoreGraphicsState()
}

/// 설명 없이 본문 폭을 채우는 그림. 여러 장이면 왼쪽부터 widths의 폭으로 나란히 놓습니다.
func panel(_ file: String, _ sources: [String], widths: [CGFloat], height: CGFloat) throws {
    let size = NSSize(width: 820, height: height)
    let gap: CGFloat = 32
    try save("docs/cards/\(file).png", size, 1.5) {
        let area = NSRect(origin: .zero, size: size)
        NSBezierPath(roundedRect: area, xRadius: 12, yRadius: 12).addClip()
        backdrop(area)
        var x = (size.width - widths.reduce(0, +) - gap * CGFloat(widths.count - 1)) / 2
        for (source, width) in zip(sources, widths) {
            framed(load(source, nil), in: NSRect(x: x, y: 18, width: width, height: height - 36), scale: 1.5)
            x += width + gap
        }
    }
}

/// inset이 있으면 그림을 자르지 않고 같은 배경 위에 올립니다.
func render(_ card: Card, width: CGFloat, picture: CGFloat, scale: CGFloat, inset: CGFloat?) throws {
    let caption: CGFloat = 58
    let size = NSSize(width: width, height: picture + caption)
    let image = load(card.source, card.crop)
    try save("docs/cards/\(card.file).png", size, scale) {
        NSBezierPath(roundedRect: NSRect(origin: .zero, size: size), xRadius: 12, yRadius: 12).addClip()
        color(0x1B2430).setFill()
        NSRect(origin: .zero, size: size).fill()
        let area = NSRect(x: 0, y: caption, width: width, height: picture)
        if let inset {
            backdrop(area)
            let room = area.insetBy(dx: inset, dy: inset)
            framed(image, in: room, scale: scale)
        } else {
            image.draw(in: area)
        }
        (card.title as NSString).draw(
            at: NSPoint(x: 14, y: 29),
            withAttributes: [
                .font: NSFont.systemFont(ofSize: 15, weight: .semibold), .foregroundColor: NSColor.white,
            ])
        (card.detail as NSString).draw(
            at: NSPoint(x: 14, y: 10),
            withAttributes: [.font: NSFont.systemFont(ofSize: 12.5), .foregroundColor: color(0xB4C0CE)])
    }
}

/// 배경 없이 모서리만 둥글게 합니다.
func rounded(_ file: String, _ source: String, crop: CGRect? = nil, width: CGFloat? = nil, radius: CGFloat)
    throws
{
    let image = load(source, crop)
    let width = width ?? image.size.width
    let area = NSRect(
        x: 0, y: 0, width: width, height: (width * image.size.height / image.size.width).rounded())
    try save("docs/cards/\(file).png", area.size, 1) {
        NSBezierPath(roundedRect: area, xRadius: radius, yRadius: radius).addClip()
        image.draw(in: area)
    }
}

/// 첫 화면은 위젯이 잘리지 않는 높이까지만 씁니다.
let desktop = CGRect(x: 0, y: 0, width: 1060, height: 561)

if CommandLine.arguments.contains("notes") {
    try FileManager.default.createDirectory(atPath: "docs/cards/notes", withIntermediateDirectories: true)
    let notes: [(Int, String, CGFloat)] = [
        (11, "dock", 173), (13, "dock", 209), (14, "dock", 210), (16, "dock", 210), (18, "search", 376),
        (20, "widget-add", 351), (23, "preview", 373), (24, "top-bar", 396), (29, "top-bar", 366),
        (30, "month", 376),
        (31, "top-bar", 460), (32, "top-bar", 460),
    ]
    for (number, name, height) in notes {
        try panel(
            "notes/windows-\(number)-\(name)", ["v1.4.0-windows.\(number):windows/docs/\(name).jpg"],
            widths: [784], height: height)
    }
    try rounded(
        "notes/windows-28-desktop", "v1.4.0-windows.28:windows/docs/desktop.jpg", crop: desktop, radius: 16)
    try rounded("notes/mac-1.8.0-widget-add", "v1.8.0:docs/widget-add.jpg", width: 1230, radius: 18)
    try rounded("notes/mac-1.10.0-widget-gallery", "v1.10.0:docs/widget-gallery.jpg", width: 1230, radius: 18)
    // 장수가 계속 늘어나므로 용량이 작은 WebP로 바꿉니다. cwebp가 필요합니다(brew install webp).
    let folder = "docs/cards/notes/"
    for name in try FileManager.default.contentsOfDirectory(atPath: folder) where name.hasSuffix(".png") {
        let convert = Process()
        convert.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        convert.arguments = [
            "cwebp", "-quiet", "-q", "90", folder + name, "-o", folder + name.dropLast(4) + ".webp",
        ]
        try convert.run()
        convert.waitUntilExit()
        guard convert.terminationStatus == 0 else { fatalError("WebP로 바꾸지 못했습니다: \(name)") }
        try FileManager.default.removeItem(atPath: folder + name)
    }
    exit(0)
}

try FileManager.default.createDirectory(atPath: "docs/cards", withIntermediateDirectories: true)
for card in widgets { try render(card, width: 270, picture: 162, scale: 2, inset: nil) }
for card in windows { try render(card, width: 408, picture: 230, scale: 2, inset: 18) }
for card in windowsWidgets { try render(card, width: 270, picture: 162, scale: 2, inset: nil) }
try panel("windows-wide-add", ["windows/docs/widget-add.jpg"], widths: [784], height: 351)
try panel("windows-wide-search", ["windows/docs/search.jpg"], widths: [784], height: 376)
try panel("windows-wide-preview", ["windows/docs/preview.jpg"], widths: [784], height: 373)
try panel("windows-wide-dock", ["windows/docs/dock.jpg"], widths: [784], height: 210)
try panel(
    "windows-wide-top-bar", ["windows/docs/top-bar.jpg", "windows/docs/month.jpg"], widths: [283, 430],
    height: 460)

// 설명 옆에 두는 작은 그림은 모서리만 둥글게 합니다.
try rounded("windows-categories", "windows/docs/categories.jpg", radius: 19)
try rounded("hero", "windows/docs/desktop.jpg", crop: desktop, radius: 16)
