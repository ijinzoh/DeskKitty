import Cocoa

/// Whether a game, a video or a browser fills a screen. macOS tells this only about the application
/// in front, so the windows on the screen are read. Their names and contents are not.
enum FullScreen {
    struct Window {
        let owner: pid_t
        let layer: Int
        let frame: R
    }

    /// - Parameters:
    ///   - area: The screen, with y pointing down as in the list of windows.
    ///   - notch: The height next to the camera, where no full screen window reaches.
    ///   - finder: The Finder. Its icons are on every desktop, but not on the space of a full screen window.
    static func fills(_ area: R, notch: CGFloat, _ windows: [Window], front: pid_t?, finder: pid_t?) -> Bool {
        let icons = Int(CGWindowLevelForKey(.desktopIconWindow))
        let desktop = windows.contains {
            $0.owner == finder && $0.layer == icons && $0.frame.intersects(area)
        }
        let below = R(x: area.minX, y: area.minY + notch, width: area.width, height: area.height - notch)
        return windows.contains {
            // A game can also lay a window over the desktop. A zoomed window ends below the menu bar.
            ($0.owner == front && $0.owner != finder && $0.layer >= 0 && $0.frame.contains(area))
                || (!desktop && $0.layer == 0 && $0.frame.contains(below))
        }
    }

    static func on(_ screen: NSScreen) -> Bool {
        guard let first = NSScreen.screens.first,
            let list = CGWindowListCopyWindowInfo(.optionOnScreenOnly, kCGNullWindowID) as? [[CFString: Any]]
        else { return false }
        let windows = list.compactMap { entry -> Window? in
            guard let owner = entry[kCGWindowOwnerPID] as? pid_t, owner != getpid(),
                let layer = entry[kCGWindowLayer] as? Int, (entry[kCGWindowAlpha] as? Double ?? 1) > 0,
                let bounds = entry[kCGWindowBounds] as? NSDictionary,
                let frame = CGRect(dictionaryRepresentation: bounds)
            else { return nil }
            return Window(owner: owner, layer: layer, frame: frame)
        }
        let f = screen.frame
        return fills(
            R(x: f.minX, y: first.frame.maxY - f.maxY, width: f.width, height: f.height),
            notch: screen.safeAreaInsets.top + (screen.safeAreaInsets.top > 0 ? 1 : 0), windows,
            front: NSWorkspace.shared.frontmostApplication?.processIdentifier,
            finder: NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder").first?
                .processIdentifier)
    }
}
