import Cocoa
import UniformTypeIdentifiers

// A separate domain keeps smoke tests out of the user's actual widget layout.
#if DESKKITTY_TESTS
    let testing = true
    let prefs = UserDefaults(suiteName: "org.deskkitty.checks." + UUID().uuidString)!
#else
    let testing = false
    let prefs = UserDefaults.standard
#endif

/// Opt-in network settings. Neither service is contacted on first launch.
enum Profile {
    static func validLogin(_ name: String) -> Bool {
        guard !name.isEmpty, name.utf8.count <= 39, !name.hasPrefix("-"), !name.hasSuffix("-"),
            !name.contains("--")
        else { return false }
        return name.utf8.allSatisfy {
            (65...90).contains($0) || (97...122).contains($0) || (48...57).contains($0) || $0 == 45
        }
    }
    /// What to say about a name that cannot be one on GitHub, or nil when it can be saved.
    static func problem(_ name: String) -> String? {
        if name.isEmpty || validLogin(name) { return nil }
        let korean = name.unicodeScalars.contains {
            (0x1100...0x11ff).contains($0.value) || (0x3130...0x318f).contains($0.value)
                || (0xac00...0xd7a3).contains($0.value)
        }
        return korean
            ? "한글로 입력되어 저장하지 않았습니다. 한/영 키로 영문으로 바꾼 뒤 다시 입력해 주세요."
            : "저장하지 않았습니다. 영문, 숫자, 하이픈만 39자까지 쓸 수 있습니다."
    }
    static var login: String {
        let raw = prefs.string(forKey: "githubUser") ?? ""
        return validLogin(raw) ? raw : ""
    }

    // Coordinates are representative city centers. Selecting a city never requests GPS access.
    struct City {
        let name: String
        let lat: Double
        let lon: Double
        init(_ name: String, _ lat: Double, _ lon: Double) {
            self.name = name
            self.lat = lat
            self.lon = lon
        }
        var forecast: URL? {
            var url = URLComponents(string: "https://api.open-meteo.com/v1/forecast")
            url?.queryItems = [
                URLQueryItem(name: "latitude", value: String(lat)),
                URLQueryItem(name: "longitude", value: String(lon)),
                URLQueryItem(name: "current", value: "temperature_2m,weather_code,is_day"),
                URLQueryItem(name: "daily", value: "temperature_2m_max,temperature_2m_min"),
                URLQueryItem(name: "timezone", value: "auto"),
                URLQueryItem(name: "forecast_days", value: "1"),
            ]
            return url?.url
        }
    }
    static let cities: [City] = [
        City("서울", 37.57, 126.98), City("부산", 35.18, 129.08), City("인천", 37.46, 126.71),
        City("대구", 35.87, 128.60), City("대전", 36.35, 127.38), City("광주", 35.16, 126.85),
        City("울산", 35.54, 129.31), City("세종", 36.48, 127.29), City("수원", 37.26, 127.03),
        City("춘천", 37.88, 127.73), City("강릉", 37.75, 128.88), City("청주", 36.64, 127.49),
        City("천안", 36.82, 127.15), City("전주", 35.82, 127.15), City("목포", 34.81, 126.39),
        City("여수", 34.76, 127.66), City("포항", 36.02, 129.34), City("창원", 35.23, 128.68),
        City("제주", 33.50, 126.53),
    ]
    static var city: City? {
        let selected = prefs.string(forKey: "weatherCity")
        return cities.first { $0.name == selected }
    }
    static var terminalHome: URL {
        if let path = prefs.string(forKey: "terminalHome") {
            let url = URL(fileURLWithPath: path, isDirectory: true)
            if directory(url) { return url }
        }
        return FileManager.default.homeDirectoryForCurrentUser
    }
}

extension DeskApp {
    /// Menus invoke these actions after tracking ends so that the picker receives keyboard focus.
    func chooseGitHub(then done: (() -> Void)? = nil) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            NSApp.activate(ignoringOtherApps: true)
            let alert = NSAlert()
            alert.messageText = "GitHub 잔디"
            alert.informativeText = "공개 기여 기록을 불러올 사용자 이름만 입력하세요. 비워 두면 연결을 해제합니다."
            let field = NSTextField(frame: R(x: 0, y: 0, width: 265, height: 26))
            field.placeholderString = "octocat"
            field.stringValue = Profile.login
            // GitHub names have no Korean letters, so the field takes the keyboard to English by itself.
            (field.cell as? NSTextFieldCell)?.allowedInputSourceLocales = [
                NSAllRomanInputSourcesLocaleIdentifier
            ]
            alert.accessoryView = field
            alert.window.initialFirstResponder = field
            alert.addButton(withTitle: "저장")
            alert.addButton(withTitle: "취소")
            while alert.runModal() == .alertFirstButtonReturn {
                let name = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
                if let problem = Profile.problem(name) {
                    alert.messageText = "저장하지 못했습니다"
                    alert.informativeText = problem
                    NSSound.beep()
                    continue
                }
                self.insights.selectLogin(name)
                if let done, !name.isEmpty {
                    done()
                } else {
                    prefs.set(!name.isEmpty, forKey: "gardenOn")
                    self.apply()
                }
                break
            }
        }
    }

    /// Right-clicking the contribution graph leads straight to its account.
    func gardenMenu() -> NSMenu {
        let menu = NSMenu()
        let name = Profile.login
        menu.addItem(
            Choice(name.isEmpty ? "GitHub 아이디 입력…" : "GitHub 아이디 바꾸기… (@" + name + ")", false) {
                [weak self] in self?.chooseGitHub()
            })
        if !name.isEmpty {
            menu.addItem(Choice("잔디 새로고침", false) { [weak self] in self?.insights.fetch(true) })
        }
        return menu
    }

    func optionsMenu() -> NSMenuItem {
        let root = NSMenuItem(title: "위젯 설정", action: nil, keyEquivalent: "")
        let menu = NSMenu()
        root.submenu = menu
        let name = Profile.login
        menu.addItem(
            Choice(name.isEmpty ? "GitHub 사용자 이름…" : "GitHub · @" + name + "…", false) { [weak self] in
                self?.chooseGitHub()
            })
        let weather = NSMenuItem(title: "날씨 지역", action: nil, keyEquivalent: "")
        let places = NSMenu()
        weather.submenu = places
        menu.addItem(weather)
        let names = [""] + Profile.cities.map { $0.name }
        for city in names {
            places.addItem(
                Choice(city.isEmpty ? "연결 안 함" : city, (Profile.city?.name ?? "") == city) { [weak self] in
                    prefs.set(city, forKey: "weatherCity")
                    self?.compact.resetWeather()
                    self?.rebuild()
                })
        }
        menu.addItem(.separator())
        menu.addItem(
            Choice("터미널 시작 폴더 선택…", false) { [weak self] in self?.chooseTerminalHome() })
        menu.addItem(
            Choice("터미널 시작 폴더를 홈으로", false) { [weak self] in
                prefs.removeObject(forKey: "terminalHome")
                guard let self else { return }
                for console in self.consoles.values { console.useStartDirectory() }
            })
        menu.addItem(.separator())
        menu.addItem(
            Choice("보조 Dock 앱 추가…", false) { [weak self] in self?.addDockApps() })
        menu.addItem(
            Choice("보조 Dock 기본값 복원", false) { [weak self] in
                prefs.removeObject(forKey: "dockApps")
                self?.dock.reload()
            })
        let everywhere = prefs.bool(forKey: "dockFullScreen")
        menu.addItem(
            Choice("전체 화면에서도 보조 Dock 열기", everywhere) { [weak self] in
                prefs.set(!everywhere, forKey: "dockFullScreen")
                self?.rebuild()
            })
        return root
    }

    /// The same as dragging apps onto the Dock. What is already there stays.
    func addDockApps() {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            func refuse() {
                let notice = NSAlert()
                notice.messageText = "보조 Dock에는 앱을 \(DockApps.limit)개까지 넣을 수 있습니다."
                notice.informativeText =
                    "지금 \(DockApps.shown.count)개가 있습니다. 뺄 앱은 보조 Dock 밖으로 끌어내거나 우클릭해서 제거하세요."
                notice.runModal()
            }
            NSApp.activate(ignoringOtherApps: true)
            guard DockApps.shown.count < DockApps.limit else { return refuse() }
            let picker = NSOpenPanel()
            picker.allowsMultipleSelection = true
            picker.allowedContentTypes = [.applicationBundle]
            picker.title = "보조 Dock에 앱 추가"
            picker.message = "추가할 앱을 선택하세요. 앱을 보조 Dock으로 끌어다 놓아도 됩니다."
            picker.prompt = "추가"
            picker.directoryURL = URL(fileURLWithPath: "/Applications")
            guard picker.runModal() == .OK else { return }
            let apps = DockApps.fresh(picker.urls.map(\.path))
            guard DockApps.shown.count + apps.count <= DockApps.limit else { return refuse() }
            DockApps.insert(apps, at: DockApps.limit)
            self.dock.reload()
        }
    }

    private func chooseTerminalHome() {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            let picker = NSOpenPanel()
            picker.canChooseFiles = false
            picker.canChooseDirectories = true
            picker.title = "터미널 시작 폴더"
            picker.message = "실행 중인 명령이 있으면 종료 후 ↻ 버튼으로 이동하세요."
            picker.directoryURL = Profile.terminalHome
            NSApp.activate(ignoringOtherApps: true)
            guard picker.runModal() == .OK, let url = picker.url else { return }
            prefs.set(url.path, forKey: "terminalHome")
            for console in self.consoles.values { console.useStartDirectory() }
        }
    }
}
