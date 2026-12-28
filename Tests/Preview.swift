import Cocoa

/// Render the README illustration with real widget drawing routines and invented data.
/// No screen capture, network requests, bookmarks or reminders are needed.
func renderPreview() throws {
    let size = NSSize(width: 824, height: 326)
    let monitor = sampleMonitor()
    let activity = sampleActivity()
    let image = bitmap(size) {
        let ctx = NSGraphicsContext.current!.cgContext
        let area = R(origin: .zero, size: size)
        NSGradient(colors: [color(0x192f46), color(0x447978), color(0xc79779)])!.draw(in: area, angle: 28)
        func glass(_ r: R, _ radius: CGFloat) {
            ctx.saveGState()
            ctx.setShadow(offset: CGSize(width: 0, height: -6), blur: 22, color: color(0x0b2037, 0.3).cgColor)
            pill(r, radius, color(0x122333, 0.5), color(0xffffff, 0.26), 0.7)
            ctx.restoreGState()
        }
        for (index, number) in ["09", "41"].enumerated() {
            let x = CGFloat(36 + index * 218)
            glass(R(x: x, y: 55, width: 200, height: 216), 25)
            for upper in [true, false] {
                ctx.draw(face(number, top: upper), in: R(x: x, y: upper ? 163 : 55, width: 200, height: 108))
            }
        }
        for (view, y) in [(monitor, 36.0), (activity, 170.0)] {
            view.frame.size = NSSize(width: 330, height: 128)
            ctx.saveGState()
            ctx.translateBy(x: 466, y: y - 4)
            glass(view.tileRect, 17)
            view.draw(view.bounds)
            ctx.restoreGState()
        }
    }
    let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    try data?.write(to: URL(fileURLWithPath: "preview.png"))
}
