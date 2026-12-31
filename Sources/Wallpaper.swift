import Cocoa

/// How bright the wallpaper is behind a card, so that clear glass is only darkened where white text needs it.
/// Nothing but a tiny copy of the picture stays in memory.
final class Wallpaper {
    static let changed = Notification.Name("DeskKittyWallpaper")

    struct Copy {
        let gray: [UInt8]
        let width: Int
        let height: Int
    }
    #if DESKKITTY_TESTS
        /// What lies behind the cards of a picture for the documentation.
        static var shown: (copy: Copy, place: R)?
    #endif
    private static var copies = [CGDirectDisplayID: (stamp: String, copy: Copy?)]()

    /// Asked now and then. The picture is only read again when it is another one.
    static func look() {
        guard CardGlass.sharp, !testing else { return }
        for screen in NSScreen.screens {
            guard let id = number(screen), let url = NSWorkspace.shared.desktopImageURL(for: screen) else {
                continue
            }
            let date = try? url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
            let stamp = "\(url.path) \(date?.timeIntervalSince1970 ?? 0)"
            guard copies[id]?.stamp != stamp else { continue }
            copies[id] = (stamp, nil)
            guard open(url) else {
                NotificationCenter.default.post(name: changed, object: nil)
                continue
            }
            DispatchQueue.global(qos: .utility).async {
                let copy = read(url)
                DispatchQueue.main.async {
                    guard copies[id]?.stamp == stamp else { return }
                    copies[id] = (stamp, copy)
                    NotificationCenter.default.post(name: changed, object: nil)
                }
            }
        }
    }

    /// macOS would ask the user for permission before a picture in one of the other folders can be read.
    private static func open(_ url: URL) -> Bool {
        let home = NSHomeDirectory()
        return ["/System/", "/Library/", home + "/Library/Application Support/", home + "/Pictures/"]
            .contains { url.path.hasPrefix($0) }
    }

    static func read(_ url: URL) -> Copy? {
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: 96,
            kCGImageSourceCreateThumbnailWithTransform: true,
        ]
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
            let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary)
        else { return nil }
        return shrink(image)
    }

    static func shrink(_ image: CGImage) -> Copy? {
        let (w, h) = (image.width, image.height)
        guard
            let context = CGContext(
                data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w,
                space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)
        else { return nil }
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        let bytes = context.data!.bindMemory(to: UInt8.self, capacity: w * h)
        return Copy(gray: Array(UnsafeBufferPointer(start: bytes, count: w * h)), width: w, height: h)
    }

    private static func number(_ screen: NSScreen) -> CGDirectDisplayID? {
        screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID
    }

    /// From 0 to 1, or nil when the picture is not known.
    static func light(_ area: R, peak: Bool = false) -> CGFloat? {
        #if DESKKITTY_TESTS
            if let shown { return light(shown.copy, area, on: shown.place, peak: peak) }
        #endif
        let middle = P(x: area.midX, y: area.midY)
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(middle) }),
            let id = number(screen),
            let copy = copies[id]?.copy
        else { return nil }
        return light(copy, area, on: screen.frame, peak: peak)
    }

    /// The brighter part of an area counts, because the text can be anywhere on it. The picture fills the screen.
    /// - Parameter peak: Take the brightest spot instead.
    static func light(_ copy: Copy, _ area: R, on screen: R, peak: Bool = false) -> CGFloat? {
        let (w, h) = (CGFloat(copy.width), CGFloat(copy.height))
        let k = max(screen.width / w, screen.height / h)
        let left = (area.minX - screen.midX) / k + w / 2
        let top = (screen.midY - area.maxY) / k + h / 2
        let columns = cells(left, area.width / k, copy.width)
        let rows = cells(top, area.height / k, copy.height)
        var all = [UInt8]()
        for y in rows { for x in columns { all.append(copy.gray[y * copy.width + x]) } }
        guard !all.isEmpty else { return nil }
        all.sort()
        return CGFloat(all[peak ? all.count - 1 : all.count * 4 / 5]) / 255
    }

    /// At least one cell, and none outside the picture.
    private static func cells(_ start: CGFloat, _ length: CGFloat, _ count: Int) -> ClosedRange<Int> {
        let first = Int(min(CGFloat(count - 1), max(0, start)))
        return first...Int(min(CGFloat(count - 1), max(CGFloat(first), start + length)))
    }
}
