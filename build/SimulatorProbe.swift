// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE in the project root.

import UIKit

// Only installed in the newly created simulator by check-ios-simulator.sh.
@main
final class SimulatorProbe: UIResponder, UIApplicationDelegate {
    var window: UIWindow?

    func application(_ application: UIApplication,
                     didFinishLaunchingWithOptions options: [UIApplication.LaunchOptionsKey: Any]?) -> Bool {
        let display = UIWindow(frame: UIScreen.main.bounds)
        display.rootViewController = GestureScreen()
        window = display
        display.makeKeyAndVisible()
        return true
    }
}

final class GestureScreen: UIViewController {
    private let status = UILabel()
    private var tapped = false

    override func viewDidLoad() {
        super.viewDidLoad()
        status.textAlignment = .center
        status.textColor = .white
        status.font = .preferredFont(forTextStyle: .largeTitle)
        status.frame = view.bounds
        status.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        view.addSubview(status)
        view.addGestureRecognizer(UITapGestureRecognizer(target: self, action: #selector(tap)))
        view.addGestureRecognizer(UIPanGestureRecognizer(target: self, action: #selector(pan(_:))))
        show("Ready for touch", .systemIndigo)
    }

    override func viewDidAppear(_ animated: Bool) {
        super.viewDidAppear(animated)
        record("ready")
    }

    override func viewWillTransition(to size: CGSize, with coordinator: UIViewControllerTransitionCoordinator) {
        super.viewWillTransition(to: size, with: coordinator)
        guard size.width > size.height, tapped else { return }
        coordinator.animate(alongsideTransition: nil) { [weak self] context in
            guard !context.isCancelled else { return }
            self?.record("landscape")
        }
    }

    @objc private func tap() {
        tapped = true
        show("Tap received", .systemBlue)
        record("tap")
    }

    @objc private func pan(_ gesture: UIPanGestureRecognizer) {
        guard tapped, gesture.state == .ended, gesture.translation(in: view).y < -60 else { return }
        show("Tap and upward swipe received", .systemTeal)
        record("swipe")
    }

    private func show(_ message: String, _ color: UIColor) {
        status.text = message
        view.backgroundColor = color
    }

    private func record(_ event: String) {
        let documents = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
        do {
            try Data(event.utf8).write(to: documents.appendingPathComponent(event), options: .atomic)
        } catch {
            fatalError("Cannot record simulator event: \(error)")
        }
    }
}
