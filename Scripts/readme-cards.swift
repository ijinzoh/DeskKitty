// README의 그림을 같은 크기의 카드로 만듭니다. 저장소 폴더에서 실행합니다.
//   swift Scripts/readme-cards.swift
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

func color(_ hex: Int) -> NSColor {
    NSColor(
        srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
        blue: CGFloat(hex & 255) / 255, alpha: 1)
}

func load(_ path: String, _ crop: CGRect?) -> NSImage {
    guard let data = FileManager.default.contents(atPath: path),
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
            NSGradient(starting: color(0x2C4A6B), ending: color(0x6E86A8))!.draw(in: area, angle: 60)
            let room = area.insetBy(dx: inset, dy: inset)
            let ratio = min(room.width / image.size.width, room.height / image.size.height)
            let fit = NSSize(width: image.size.width * ratio, height: image.size.height * ratio)
            let frame = NSRect(
                x: area.midX - fit.width / 2, y: area.midY - fit.height / 2, width: fit.width,
                height: fit.height)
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

try FileManager.default.createDirectory(atPath: "docs/cards", withIntermediateDirectories: true)
for card in widgets { try render(card, width: 270, picture: 162, scale: 2, inset: nil) }
for card in windows { try render(card, width: 408, picture: 230, scale: 2, inset: 18) }

// 첫 화면은 위젯이 잘리지 않는 높이까지만 씁니다.
let hero = load("windows/docs/desktop.jpg", CGRect(x: 0, y: 0, width: 1060, height: 561))
try save("docs/cards/hero.png", NSSize(width: 1060, height: 561), 1) {
    NSBezierPath(roundedRect: NSRect(x: 0, y: 0, width: 1060, height: 561), xRadius: 16, yRadius: 16)
        .addClip()
    hero.draw(in: NSRect(x: 0, y: 0, width: 1060, height: 561))
}
