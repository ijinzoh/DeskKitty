import Cocoa

/// Render the README illustration with real widget drawing routines and invented data.
/// No network requests, bookmarks or reminders are needed.
func renderPreview() throws {
    let size = NSSize(width: 824, height: 326)
    let monitor = sampleMonitor()
    let activity = sampleActivity()
    WidgetPreview.covers = GlassShot.covers
    let area = R(origin: .zero, size: size)
    func ground() { GlassShot.hills([0x192f46, 0x447978, 0xc79779], in: area) }
    func draw() {
        WidgetPreview.clock(R(x: 36, y: 55, width: 418, height: 216))
        for (view, y) in [(monitor, 36.0), (activity, 170.0)] {
            WidgetPreview.tile(view, in: R(x: 474, y: y, width: 314, height: 120))
        }
    }
    let image = GlassShot.picture(size, ground: ground, draw: draw)
    let data = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    try data?.write(to: URL(fileURLWithPath: "preview.png"))
}
