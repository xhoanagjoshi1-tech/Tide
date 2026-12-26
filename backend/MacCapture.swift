import AppKit
import ApplicationServices

if CommandLine.arguments.contains("--permission") {
    let prompt = CommandLine.arguments.contains("--prompt")
    let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: prompt] as CFDictionary
    print(AXIsProcessTrustedWithOptions(options) ? "yes" : "no")
    exit(0)
}

let workspace = NSWorkspace.shared
if CommandLine.arguments.contains("--list") {
    for app in workspace.runningApplications where app.activationPolicy == .regular {
        if let id = app.bundleIdentifier { print(id) }
    }
    exit(0)
}

var notifySampler: (() -> Void)?
let allowed = Set(CommandLine.arguments.dropFirst().map { $0.lowercased() })
// Notifications only wake the sampler. It rechecks permissions and the frontmost app.
if CommandLine.arguments.contains("--watch") {
    var observer: AXObserver?
    var pending: DispatchWorkItem?
    func signal() {
        pending?.cancel()
        let item = DispatchWorkItem { FileHandle.standardOutput.write(Data([10])) }
        pending = item
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(160), execute: item)
    }
    func attach() {
        if let old = observer {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(old), .defaultMode)
            observer = nil
        }
        guard let app = workspace.frontmostApplication,
              let id = app.bundleIdentifier, allowed.contains(id.lowercased()),
              AXIsProcessTrusted() else { return }
        signal()
        let pid = app.processIdentifier
        guard AXObserverCreate(pid, { _, _, _, _ in notifySampler?() }, &observer) == .success,
              let current = observer else { return }
        let element = AXUIElementCreateApplication(pid)
        for name in [kAXFocusedWindowChangedNotification, kAXFocusedUIElementChangedNotification,
                     kAXTitleChangedNotification, kAXValueChangedNotification] {
            AXObserverAddNotification(current, element, name as CFString, nil)
        }
        CFRunLoopAddSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(current), .defaultMode)
    }
    notifySampler = signal
    let parent = getppid()
    _ = Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { _ in
        if getppid() != parent { exit(0) }
    }
    _ = workspace.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification,
        object: nil, queue: .main) { _ in attach() }
    attach()
    RunLoop.main.run()
    exit(0)
}
guard let app = workspace.frontmostApplication, let id = app.bundleIdentifier,
      allowed.contains(id.lowercased()) else { exit(0) }
guard AXIsProcessTrusted() else { exit(2) }

func attribute(_ element: AXUIElement, _ key: String) -> CFTypeRef? {
    var value: CFTypeRef?
    guard AXUIElementCopyAttributeValue(element, key as CFString, &value) == .success else { return nil }
    return value
}

let process = AXUIElementCreateApplication(app.processIdentifier)
guard let focused = attribute(process, kAXFocusedWindowAttribute),
      CFGetTypeID(focused) == AXUIElementGetTypeID() else { exit(0) }
let window = focused as! AXUIElement
guard let title = attribute(window, kAXTitleAttribute) as? String,
      !title.isEmpty, !["incognito","private","inprivate","password","fjalëkalim"].contains(where: title.localizedCaseInsensitiveContains)
else { exit(0) }

var budget = 600
var lines = [String]()
var seen = Set<String>()
var pageURL = ""
func collect(_ element: AXUIElement, depth: Int) {
    guard depth < 24, budget > 0 else { return }
    budget -= 1
    guard let role = attribute(element, kAXRoleAttribute) as? String,
          attribute(element, kAXSubroleAttribute) as? String != "AXSecureTextField",
          role != "AXTextField" else { return }
    // The first web area is the page itself; later ones are embedded frames.
    if role == "AXWebArea", pageURL.isEmpty, let address = attribute(element, "AXURL") as? URL {
        pageURL = address.absoluteString
    }
    var text: String?
    if role == "AXStaticText" {
        text = attribute(element, kAXValueAttribute) as? String
    } else if role == "AXTextArea", let range = attribute(element, kAXVisibleCharacterRangeAttribute) {
        var value: CFTypeRef?
        if AXUIElementCopyParameterizedAttributeValue(element, kAXStringForRangeParameterizedAttribute as CFString, range, &value) == .success {
            text = value as? String
        }
    }
    if let line = text?.trimmingCharacters(in: .whitespacesAndNewlines), line.count > 1,
       seen.insert(line).inserted { lines.append(String(line.prefix(5000))) }
    let children = attribute(element, kAXVisibleChildrenAttribute) ?? attribute(element, kAXChildrenAttribute)
    for child in children as? [AXUIElement] ?? [] {
        if budget <= 0 { break }
        collect(child, depth: depth + 1)
    }
}
collect(window, depth: 0)
if !lines.isEmpty, workspace.frontmostApplication?.processIdentifier == app.processIdentifier,
   attribute(window, kAXTitleAttribute) as? String == title {
    FileHandle.standardOutput.write(try JSONEncoder().encode([id,title,lines.joined(separator:"\n"),pageURL]))
}
