import Cocoa

extension DeskApp {
    func checkQuickMenu() {
        guard testing, let menu = status.menu else { return }
        precondition(menu.items.count == 5 && menu.items[1].isSeparatorItem)
        precondition(menu.items[0].title == "DeskKitty  ·  위젯 10개")
        precondition(menu.items[0].view?.frame.size == NSSize(width: 254, height: 44))
        precondition(menu.items.suffix(3).map(\.title) == ["위젯 편집…", "위젯 관리", "더 보기"])
        precondition(menu.items.suffix(3).allSatisfy { $0.image != nil })
        let widgets = menu.items[3].submenu!
        let extras = menu.items[4].submenu!
        let folders = widgets.item(withTitle: "보관함 관리")!.submenu!
        let layout = widgets.item(withTitle: "크기와 배치")!.submenu!
        precondition(folders.item(withTitle: "원본 폴더 아이콘 복구")?.action != nil)
        precondition(layout.item(withTitle: "시계 배경 불투명도")?.submenu != nil)
        precondition(widgets.item(withTitle: "미리 알림 미리보기")?.submenu != nil)
        precondition(extras.item(withTitle: "버그 기록…")?.action != nil)
        precondition(extras.item(withTitle: "DeskKitty 종료")?.keyEquivalent == "q")
        precondition(widgets.item(withTitle: "위젯 설정")?.submenu?.item(withTitle: "날씨 지역") != nil)
        precondition(layout.item(withTitle: "배치 방식")?.submenu?.item(withTitle: "스마트 배치")?.state == .on)
        precondition(
            widgets.item(withTitle: "미리 알림 미리보기")?.submenu?.item(withTitle: "위젯 높이에 맞춤")?.state == .off)
        let click = NSEvent.mouseEvent(
            with: .rightMouseDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0,
            context: nil, eventNumber: 0, clickCount: 1, pressure: 0)!
        let saved = prefs.string(forKey: "githubUser")
        prefs.set("octocat", forKey: "githubUser")
        precondition(
            insights.grass.menu(for: click)?.items.map(\.title) == ["GitHub 아이디 바꾸기… (@octocat)", "잔디 새로고침"])
        prefs.set("", forKey: "githubUser")
        precondition(insights.grass.menu(for: click)?.items.map(\.title) == ["GitHub 아이디 입력…"])
        prefs.set(saved, forKey: "githubUser")
        precondition(insights.monitor.menu(for: click) == nil)
        precondition(Profile.problem("") == nil && Profile.problem("octo-cat") == nil)
        precondition(Profile.problem("ㅑㅓㅑㅜ캐ㅗ")!.contains("한/영"))
        precondition(Profile.problem("-octocat")!.contains("하이픈"))
        for expected in [false, true] {
            let row = status.menu!.items[3].submenu!.item(withTitle: "포모도로 알림음") as! Choice
            precondition(row.state == (expected ? .off : .on))
            row.performChoice()
            precondition(prefs.bool(forKey: FocusChime.key) == expected)
        }
        // Widgets are added and removed in the editor. The menu only keeps what is not a widget.
        for key in Piece.kinds { precondition(widgets.item(withTitle: key.label) == nil) }
        for expected in [false, true] {
            let row = status.menu!.items[3].submenu!.item(withTitle: "왼쪽 보조 Dock") as! Choice
            precondition(row.state == (expected ? .off : .on))
            row.performChoice()
            precondition(prefs.bool(forKey: "dock") == expected)
        }
        func flip(_ key: Piece) {
            prefs.set(!prefs.bool(forKey: key.switchKey), forKey: key.switchKey)
            apply()
        }
        let cards = [Piece.weather, .calendar, .reminders]
        let pieces = Piece.allCases.filter(editor.shown)
        for (i, card) in cards.enumerated() {
            let before = pieces.map { editor.frame($0) }
            flip(card)
            for j in 0..<3 { precondition(compact.windows[j].isVisible == (i != j)) }
            precondition(status.menu!.items[0].title.hasSuffix("9개") && cardsOn)
            precondition(pieces.map { editor.frame($0) } == before)
            flip(card)
            precondition(
                compact.windows[i].isVisible
                    && pieces.map { editor.frame($0) } == before)
        }
        for card in cards { flip(card) }
        precondition(!cardsOn && status.menu!.items[0].title.hasSuffix("7개"))
        for card in cards { flip(card) }
        precondition(cardDefaults(nil).values.allSatisfy { $0 as? Bool == true })
        precondition(cardDefaults(true).values.allSatisfy { $0 as? Bool == true })
        precondition(
            cardDefaults(false).count == 3 && cardDefaults(false).values.allSatisfy { $0 as? Bool == false })
        print("PASS separate weather, calendar and reminders switches, stable neighbours and old setting")
        flip(.monitor)
        precondition(status.menu!.items[0].title.hasSuffix("9개"))
        flip(.monitor)
        precondition(status.menu!.items[0].title.hasSuffix("10개"))
        (status.menu!.items[2] as! Choice).performChoice()
        precondition(editor.active && status.menu!.items[0].title.contains("편집 중"))
        precondition(status.menu!.items[4].submenu!.numberOfItems == 12)
        (status.menu!.items[3] as! Choice).performChoice()
        precondition(!editor.active && status.menu!.numberOfItems == 5)
        print("PASS compact menu, header, toggles, edit/cancel, submenus and quit shortcut")
    }
}
