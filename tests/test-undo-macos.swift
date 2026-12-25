import AppKit
import Foundation
import Darwin

setvbuf(stdout, nil, _IOLBF, 0)
let helper = CommandLine.arguments[1]
let root = CommandLine.arguments[2]
let board = NSPasteboard.withUniqueName()
var environment = ProcessInfo.processInfo.environment
environment["MD_CLIP_TEST_PASTEBOARD"] = board.name.rawValue
environment["MD_CLIP_TEST_DIRECTORY"] = root + "/service"
let service = environment["MD_CLIP_TEST_DIRECTORY"]!
let replyGate = root + "/reply-gate"
environment["MD_CLIP_TEST_REPLY_GATE"] = replyGate
let writeFailure = root + "/write-failure"
environment["MD_CLIP_TEST_WRITE_FAILURE"] = writeFailure
struct Result { let status: Int32; let output: String; let error: String }
func launch(_ arguments: [String], _ input: Data? = nil) -> (Process, Pipe, Pipe) {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: helper)
    process.arguments = arguments == ["--worker"] ? arguments + [String(getpid())] : arguments
    process.environment = environment
    let output = Pipe(), error = Pipe()
    process.standardOutput = output
    process.standardError = error
    if let input {
        let pipe = Pipe()
        process.standardInput = pipe
        try! process.run()
        try! pipe.fileHandleForWriting.write(contentsOf: input)
        try! pipe.fileHandleForWriting.close()
    } else {
        process.standardInput = FileHandle.nullDevice
        try! process.run()
    }
    return (process, output, error)
}
func finish(_ launched: (Process, Pipe, Pipe)) -> Result {
    let (process, output, error) = launched
    let deadline = Date().addingTimeInterval(35)
    while process.isRunning && Date() < deadline {
        _ = RunLoop.current.run(mode: .default, before: Date().addingTimeInterval(0.01))
    }
    precondition(!process.isRunning, "Helper timed out")
    return Result(status: process.terminationStatus,
                  output: String(decoding: output.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines),
                  error: String(decoding: error.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self))
}
func call(_ arguments: [String], _ input: Data? = nil) -> Result { finish(launch(arguments, input)) }
func expect(_ result: Result, _ status: Int32, _ reason: String) {
    precondition(result.status == status, "\(reason): expected \(status), got \(result.status), \(result.error)")
}
struct UndoStatus: Decodable { let version: Int; let undo_available: Bool; let pending_valid: Bool }
func status(_ token: String? = nil) -> UndoStatus {
    let result = call(token.map { ["status", $0] } ?? ["status"])
    expect(result, 0, "status")
    let value = try! JSONDecoder().decode(UndoStatus.self, from: Data(result.output.utf8))
    precondition(value.version == 1)
    return value
}
func prepare(_ command: String = "prepare") -> String {
    let result = call([command])
    expect(result, 0, command)
    precondition(UUID(uuidString: result.output) != nil)
    return result.output
}
func prepareUnsecured() -> String {
    let result = call(["prepare-optional"])
    expect(result, 0, "prepare-optional without snapshot")
    let prefix = "unsecured:"
    precondition(result.output.hasPrefix(prefix), "Missing unsecured prefix")
    let token = String(result.output.dropFirst(prefix.count))
    precondition(UUID(uuidString: token) != nil)
    precondition(status(token).pending_valid)
    return token
}
func replace(_ token: String, _ bytes: Data = Data("**Markdown**\n".utf8)) {
    expect(call(["replace", token], bytes), 0, "replace")
}
func write(_ contents: [[String: Data]]) {
    let objects = contents.map { formats -> NSPasteboardItem in
        let item = NSPasteboardItem()
        for (type, bytes) in formats { precondition(item.setData(bytes, forType: NSPasteboard.PasteboardType(type))) }
        return item
    }
    board.clearContents()
    if !objects.isEmpty { precondition(board.writeObjects(objects), "Private pasteboard unavailable: run outside sandbox") }
}
// Dieser Leser teilt keinen Capture-Code mit dem Produkt.
func readRaw() -> [[String: Data]] {
    // Auch ältere AppKit-Versionen sollen vor dem unabhängigen Lesen den
    // Eigentümerwechsel sehen, statt den lokal zwischengespeicherten Stand.
    _ = board.changeCount
    return (board.pasteboardItems ?? []).map { item in
        var result: [String: Data] = [:]
        for type in item.types {
            guard let bytes = item.data(forType: type) else { fatalError("Unmaterializable type in independent reader") }
            result[type.rawValue] = Data(Array(bytes))
        }
        return result
    }
}
func unchanged(_ count: Int, _ expected: [[String: Data]]) {
    precondition(board.changeCount == count, "Rejected request changed ownership")
    precondition(readRaw() == expected, "Rejected request changed content")
}
func pause(_ seconds: Double) {
    let until = Date().addingTimeInterval(seconds)
    while Date() < until { _ = RunLoop.current.run(mode: .default, before: Date().addingTimeInterval(0.01)) }
}
func stop() { _ = call(["stop"]) }
func connectServiceSocket() -> Int32 {
    let fd = socket(AF_UNIX, SOCK_STREAM, 0)
    precondition(fd >= 0)
    var enabled: Int32 = 1, limit = timeval(tv_sec: 3, tv_usec: 0)
    precondition(setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &enabled, socklen_t(MemoryLayout<Int32>.size)) == 0)
    precondition(setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size)) == 0)
    var address = sockaddr_un()
    address.sun_family = sa_family_t(AF_UNIX); address.sun_len = UInt8(MemoryLayout<sockaddr_un>.size)
    let path = Array((service + "/service.sock").utf8) + [0]
    precondition(path.count <= MemoryLayout.size(ofValue: address.sun_path))
    withUnsafeMutableBytes(of: &address.sun_path) { $0.copyBytes(from: path) }
    precondition(withUnsafePointer(to: &address) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) } } == 0)
    return fd
}
func sendRequest(_ request: [String: Any], to fd: Int32) {
    let payload = try! JSONSerialization.data(withJSONObject: request), size = UInt32(payload.count)
    let bytes = Data([UInt8(size >> 24), UInt8((size >> 16) & 255), UInt8((size >> 8) & 255), UInt8(size & 255)]) + payload
    var offset = 0
    while offset < bytes.count {
        let count = bytes.withUnsafeBytes { Darwin.write(fd, $0.baseAddress!.advanced(by: offset), bytes.count-offset) }
        precondition(count > 0); offset += count
    }
}
func statusAfterUnreadReply(_ request: [String: Any], token: String? = nil) -> UndoStatus {
    let files = FileManager.default
    let acknowledged = replyGate + ".ready"
    precondition(files.createFile(atPath: replyGate, contents: nil))
    let fd = connectServiceSocket()
    sendRequest(request, to: fd)
    // Erst nach verarbeitetem Request schließen, dann die Antwort freigeben.
    // Auf Darwin kann der Dienst nach einem bloßen SHUT_RD weiter schreiben.
    let deadline = Date().addingTimeInterval(10)
    while !files.fileExists(atPath: acknowledged) && Date() < deadline {
        pause(0.01)
    }
    precondition(files.fileExists(atPath: acknowledged), "Undo service did not reach the reply gate")
    precondition(close(fd) == 0)
    try! files.removeItem(atPath: acknowledged)
    try! files.removeItem(atPath: replyGate)
    return status(token)
}
defer { stop(); board.releaseGlobally() }
expect(call(["available"]), 0, "available without clipboard reads")
precondition(!FileManager.default.fileExists(atPath: service), "available created state")
expect(call(["undo"]), 1, "no undo state")

let original: [[String: Data]] = [
    ["public.utf8-plain-text": Data("Grüße\nFORMAT_SENTINEL_dab787ee".utf8),
     "public.html": Data("<b>Grüße</b>".utf8),
     "public.rtf": Data("{\\rtf1\\ansi Grüße}".utf8),
     "public.png": Data([137, 80, 78, 71, 0, 255, 128, 10]),
     "org.example.md-clip.binary": Data([0, 255, 128, 10])],
    ["org.example.md-clip.empty": Data(), "org.example.md-clip.second": Data([1, 2, 3])]
]
write(original)
let raw = readRaw()
precondition(raw.count == 2)
for (index, item) in original.enumerated() { for (type, bytes) in item { precondition(raw[index][type] == bytes) } }
do {
    precondition(mkdir(service, 0o700) == 0)
    let lock = open(service + "/service.lock", O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
    precondition(lock >= 0 && flock(lock, LOCK_EX) == 0)
    let started = root + "/first-daemon"
    environment["MD_CLIP_TEST_DAEMON_START"] = started
    let preparing = launch(["prepare-optional"])
    let firstDeadline = Date().addingTimeInterval(2)
    var firstPID: pid_t?
    repeat {
        if let value = try? String(contentsOfFile: started, encoding: .utf8) { firstPID = pid_t(value) }
        if firstPID == nil { pause(0.01) }
    } while firstPID == nil && Date() < firstDeadline
    guard let firstPID else { fatalError("First daemon attempt did not start") }
    while kill(firstPID, 0) == 0 && Date() < firstDeadline { pause(0.01) }
    precondition(kill(firstPID, 0) == -1 && errno == ESRCH, "First daemon did not exit while the lock was held")
    precondition(close(lock) == 0)
    let prepared = finish(preparing)
    expect(prepared, 0, "prepare-optional retries after a daemon lock collision")
    precondition(UUID(uuidString: prepared.output) != nil)
    expect(call(["cancel", prepared.output]), 0, "discard retried request")
    environment.removeValue(forKey: "MD_CLIP_TEST_DAEMON_START")
    print("PASS: prepare-optional startet nach einer Dienstsperrkollision erneut")
}
let token = prepare("prepare-optional")
precondition(status(token).pending_valid && !status(token).undo_available)
let before = board.changeCount
expect(call(["cancel", UUID().uuidString]), 1, "wrong cancel token")
expect(call(["replace", UUID().uuidString], Data("wrong".utf8)), 1, "wrong replace token")
unchanged(before, raw)
replace(token)
precondition(status().undo_available && !status(token).pending_valid)
precondition(board.string(forType: .string) == "**Markdown**\n")
expect(call(["undo"]), 0, "undo")
precondition(readRaw() == raw, "Full-format undo differs from original")
let restored = board.changeCount
expect(call(["undo"]), 1, "once-only undo")
unchanged(restored, raw)
print("PASS: 2 Items, HTML/RTF/Bild/custom/binär/leer bytegenau; Token und einmaliges Undo")

write(original); replace(prepare())
do {
    let previous = readRaw(), count = board.changeCount
    precondition(statusAfterUnreadReply(["command":"prepare"]).undo_available)
    let next = prepare()
    unchanged(count, previous)
    expect(call(["cancel",next]),0,"cancel after failed prepare reply")
    expect(call(["undo"]),0,"previous undo after failed prepare reply")
    precondition(readRaw()==raw)
}
print("PASS: fehlgeschlagene prepare-Antwort gibt neuen Token frei und erhält vollständiges Undo")

write(original); replace(prepare())
do {
    let token = prepare(), previous = readRaw(), count = board.changeCount
    for request: [String: Any] in [["command":"prepare"], ["command":[]], ["command":"status","token":token]] {
        let state = statusAfterUnreadReply(request, token: token)
        precondition(state.pending_valid && state.undo_available)
        unchanged(count, previous)
    }
    expect(call(["cancel",token]),0,"existing prepare after unread rejections")
    expect(call(["undo"]),0,"previous undo after unread rejections")
    precondition(readRaw()==raw)
}
print("PASS: nicht empfangene Busy-/Fehler-/Status-Antwort verwirft keinen gültigen fremden Token")

write(original)
do {
    let token = prepare()
    let replacement = Data("replacement".utf8)
    let state = statusAfterUnreadReply(
        ["command":"replace", "token":token, "bytes":replacement.base64EncodedString()], token: token)
    precondition(state.undo_available, "Successful replace needs an undo entry")
    precondition(!state.pending_valid, "Successful replace consumes the pending token")
    precondition(readRaw().first?[NSPasteboard.PasteboardType.string.rawValue] == replacement,
                 "Independent reader did not receive replacement")
    expect(call(["undo"]),0,"undo after unread successful replace")
    precondition(readRaw()==raw)
}
print("PASS: erfolgreiche Ersetzung und ihr Undo bleiben bei fehlgeschlagener Antwort erhalten")

write(original)
do {
    let token = prepare(), count = board.changeCount
    expect(call(["replace", token], Data([255])), 1, "invalid UTF-8 before replacing")
    unchanged(count, raw)
    precondition(status(token).pending_valid)
    try! Data("fail".utf8).write(to: URL(fileURLWithPath: writeFailure))
    expect(call(["replace", token], Data("Markdown".utf8)), 3, "write failure after clear")
    precondition(board.changeCount != count && readRaw().isEmpty)
    let failed = status(token)
    precondition(failed.undo_available && !failed.pending_valid)
    expect(call(["undo"]), 0, "undo after failed replace")
    precondition(readRaw() == raw)
}
print("PASS: Schreibfehler nach dem Leeren erhält die Sicherung für Undo")

replace(prepare())
try! Data("exit".utf8).write(to: URL(fileURLWithPath: writeFailure))
expect(call(["undo"]), 1, "worker exit after clear during undo")
precondition(readRaw().isEmpty && status().undo_available)
expect(call(["undo"]), 0, "retry undo after worker exit")
precondition(readRaw() == raw && !status().undo_available)
print("PASS: Worker-Abbruch beim Wiederherstellen lässt Undo erneut zu")

do {
    let token = prepare()
    let gate = URL(fileURLWithPath: writeFailure)
    let ready = URL(fileURLWithPath: writeFailure + ".ready")
    try! Data("wait".utf8).write(to: gate)
    let replacing = launch(["replace", token], Data("Markdown".utf8))
    let deadline = Date().addingTimeInterval(5)
    while !FileManager.default.fileExists(atPath: ready.path) && Date() < deadline {
        pause(0.01)
    }
    precondition(FileManager.default.fileExists(atPath: ready.path), "Worker did not reach the write gate")
    write([["public.utf8-plain-text": Data("concurrent copy".utf8)]])
    let count = board.changeCount, external = readRaw()
    try! FileManager.default.removeItem(at: gate)
    try! FileManager.default.removeItem(at: ready)
    expect(finish(replacing), 3, "write failure with intervening copy")
    let failed = status(token)
    precondition(!failed.undo_available && !failed.pending_valid)
    expect(call(["undo"]), 1, "undo must not overwrite an intervening copy")
    unchanged(count, external)
}
print("PASS: neue Kopie während des Schreibfehlers bleibt erhalten")

write([])
let emptyToken = prepare()
replace(emptyToken)
expect(call(["undo"]), 0, "empty clipboard undo")
precondition(readRaw().isEmpty)
print("PASS: leeres Clipboard wiederhergestellt")

write(original)
let changedToken = prepare()
write([["public.utf8-plain-text": Data("NEW COPY".utf8)]])
let copyCount = board.changeCount, newCopy = readRaw()
expect(call(["replace", changedToken], Data("must not replace".utf8)), 1, "changed since prepare")
unchanged(copyCount, newCopy)

write(original)
replace(prepare())
let markdown = readRaw()
write(markdown)
let sameCount = board.changeCount
expect(call(["undo"]), 1, "same bytes new ownership")
unchanged(sameCount, markdown)
print("PASS: neue Eigentümerschaft verwirft prepare/undo auch bei identischen Bytes")

write(original)
let first = launch(["prepare"]), second = launch(["prepare"])
let a = finish(first), b = finish(second)
precondition([a.status, b.status].sorted() == [0, 1], "Concurrent prepare must have one winner")
expect(call(["cancel", a.status == 0 ? a.output : b.output]), 0, "cancel winner")
replace(prepare())
let next = prepare()
precondition(status(next).pending_valid && status(next).undo_available)
expect(call(["prepare"]), 1, "busy prepare")
expect(call(["cancel", next]), 0, "cancel leaves previous undo")
expect(call(["undo"]), 0, "failed subsequent prepare preserves undo")
precondition(readRaw() == raw)
print("PASS: gleichzeitiges prepare, cancel und bestehendes Undo nach abgelehntem prepare")

final class Provider: NSObject, NSPasteboardItemDataProvider {
    enum Mode { case missing, mutate, delayed, mutateAndDelay }
    let mode: Mode
    var calls = 0
    init(_ mode: Mode) { self.mode = mode }
    func pasteboard(_ pasteboard: NSPasteboard?, item: NSPasteboardItem, provideDataForType type: NSPasteboard.PasteboardType) {
        calls += 1
        switch mode {
        case .missing: break
        case .mutate, .mutateAndDelay:
            write([["public.utf8-plain-text": Data("NEW OWNER".utf8)]])
            if mode == .mutateAndDelay { Thread.sleep(forTimeInterval: 3) }
            _ = item.setData(Data("OLD OWNER".utf8), forType: type)
        case .delayed:
            Thread.sleep(forTimeInterval: 3)
            _ = item.setData(Data("late".utf8), forType: type)
        }
    }
}
func writeProvider(_ provider: Provider) {
    let item = NSPasteboardItem()
    precondition(item.setString("readable", forType: .string))
    precondition(item.setDataProvider(provider, forTypes: [NSPasteboard.PasteboardType("org.example.md-clip.promised")]))
    board.clearContents()
    precondition(board.writeObjects([item]))
}
let missing = Provider(.missing)
writeProvider(missing)
let missingCount = board.changeCount
expect(call(["prepare"]), 1, "missing provider data")
precondition(missing.calls > 0 && board.changeCount == missingCount)
precondition(board.string(forType: .string) == "readable")
let unsecured = prepareUnsecured()
precondition(board.changeCount == missingCount && !status(unsecured).undo_available)
expect(call(["prepare-optional"]), 1, "busy optional preparation")
expect(call(["cancel", unsecured]), 0, "cancel unsecured preparation")
precondition(!status(unsecured).pending_valid && board.changeCount == missingCount)
let toReplace = prepareUnsecured()
replace(toReplace)
precondition(board.string(forType: .string) == "**Markdown**\n")
precondition(!status(toReplace).pending_valid && !status().undo_available)
expect(call(["undo"]), 1, "no undo after unsecured replacement")
let missingAgain = Provider(.missing)
writeProvider(missingAgain)
let changedUnsecured = prepareUnsecured()
precondition(missingAgain.calls > 0)
write(original)
let changedCount = board.changeCount
precondition(!status(changedUnsecured).pending_valid)
expect(call(["replace", changedUnsecured], Data("must not replace".utf8)), 1, "unsecured generation changed")
unchanged(changedCount, raw)
for command in ["prepare", "prepare-optional"] {
    let changing = Provider(.mutate)
    writeProvider(changing)
    let result = call([command])
    expect(result, 1, "ownership during read")
    precondition(result.output.isEmpty)
    precondition(changing.calls > 0 && board.string(forType: .string) == "NEW OWNER")
}
print("PASS: optionale Sicherung bei nicht materialisierbarem Typ, Abbruch, Ersetzen ohne Undo und Eigentümerwechsel")

for type in ["Apple files promise pasteboard type", "com.apple.pasteboard.promised-file-url", "com.apple.pasteboard.promised-file-content-type"] {
    if type == "Apple files promise pasteboard type" {
        let legacy = NSPasteboard.PasteboardType(type)
        board.declareTypes([legacy], owner: nil)
        precondition(board.setData(Data("readable descriptor".utf8), forType: legacy))
    } else {
        write([[type: Data("readable descriptor".utf8)]])
    }
    let count = board.changeCount, expected = readRaw()
    expect(call(["prepare"]), 1, "file promise")
    let token = prepareUnsecured()
    unchanged(count, expected)
    expect(call(["cancel", token]), 0, "cancel unsecured file promise")
}
write([["public.file-url": Data("file:///tmp/materialized-file".utf8)]])
let fileURL = readRaw()
replace(prepare())
expect(call(["undo"]), 0, "materialized file URL")
precondition(readRaw() == fileURL)
print("PASS: Dateiversprechen abgelehnt, materialisierte Datei-URL erhalten")

var types: [String: Data] = [:]
for index in 0..<129 { types["org.example.md-clip.type\(index)"] = Data([UInt8(index)]) }
write([types])
let excessiveCount = board.changeCount, excessive = readRaw()
expect(call(["prepare"]), 1, "129 formats")
let excessiveToken = prepareUnsecured()
unchanged(excessiveCount, excessive)
expect(call(["cancel", excessiveToken]), 0, "cancel unsecured format limit")
types.removeValue(forKey: "org.example.md-clip.type128")
struct WorkerSnapshot: Codable {
    struct Format: Codable, Equatable {
        let type: String
        let bytes: Data
    }

    let count: Int
    var items: [[Format]]
}

struct WorkerReply: Decodable {
    let status: Int
    let snapshot: WorkerSnapshot?
}

struct RestoreRequest: Encodable {
    let command = "restore"
    let snapshot: WorkerSnapshot
    let count: Int
}

func captureInOtherProcess() -> WorkerSnapshot {
    let result = call(["--worker"], Data("{\"command\":\"capture\"}".utf8))
    expect(result, 0, "independent capture process")
    let reply = try! JSONDecoder().decode(WorkerReply.self, from: Data(result.output.utf8))
    guard reply.status == 0, let snapshot = reply.snapshot else { fatalError("Clipboard capture failed") }
    return snapshot
}

func restoreInOtherProcess(_ snapshot: WorkerSnapshot) -> Result {
    let request = RestoreRequest(snapshot: snapshot, count: board.changeCount)
    return call(["--worker"], try! JSONEncoder().encode(request))
}

write([types])
let duplicateCount = board.changeCount
var duplicated = captureInOtherProcess()
duplicated.items[0].append(.init(type: duplicated.items[0][0].type, bytes: Data([255])))
let duplicateResult = restoreInOtherProcess(duplicated)
expect(duplicateResult, 0, "duplicate format worker response")
let duplicateReply = try! JSONDecoder().decode(WorkerReply.self, from: Data(duplicateResult.output.utf8))
precondition(duplicateReply.status == 1, "Worker accepted a duplicate format")
unchanged(duplicateCount, [types])

for _ in 0..<10 {
    write([types])
    let maximumTypes = readRaw()
    let originalCapture = captureInOtherProcess()
    write([["public.utf8-plain-text": Data("replaced before direct restore".utf8)]])
    let direct = restoreInOtherProcess(originalCapture)
    expect(direct, 0, "direct 128 format writer process")
    let directReply = try! JSONDecoder().decode(WorkerReply.self, from: Data(direct.output.utf8))
    precondition(directReply.status == 0, "Direct writer did not restore the 128 formats")
    precondition(readRaw() == maximumTypes, "Direct writer lost formats")
    precondition(captureInOtherProcess().items == originalCapture.items, "Direct writer changed independent format bytes")

    replace(prepare())
    expect(call(["undo"]), 0, "128 formats exact limit")
    precondition(readRaw() == maximumTypes, "Undo lost formats")
    precondition(captureInOtherProcess().items == originalCapture.items, "Undo changed independent format bytes")
}
write([["org.example.md-clip.large": Data(repeating: 255, count: 64 * 1024 * 1024 + 1)]])
let largeCount = board.changeCount
expect(call(["prepare"]), 1, "over 64 MiB")
let largeToken = prepareUnsecured()
precondition(board.changeCount == largeCount)
expect(call(["cancel", largeToken]), 0, "cancel unsecured size limit")
write([["org.example.md-clip.large": Data(repeating: 255, count: 64 * 1024 * 1024)]])
let maxToken = prepare()
replace(maxToken)
expect(call(["undo"]), 0, "64 MiB exact limit including base64 slashes")
precondition(readRaw().first?["org.example.md-clip.large"]?.count == 64 * 1024 * 1024)
print("PASS: 128-Format- und 64-MiB-Grenzen; genau 64 MiB erhalten")

let files = try! FileManager.default.contentsOfDirectory(atPath: service)
precondition(Set(files) == Set(["service.sock", "service.lock"]))
let attributes = try! FileManager.default.attributesOfItem(atPath: service)
precondition((attributes[.posixPermissions] as! NSNumber).intValue == 0o700)
let socketAttributes = try! FileManager.default.attributesOfItem(atPath: service + "/service.sock")
precondition((socketAttributes[.posixPermissions] as! NSNumber).intValue == 0o600)
precondition((try! Data(contentsOf: URL(fileURLWithPath: service + "/service.lock"))).isEmpty)
print("PASS: keine Inhaltsdateien; Dienstordner0700 und Socket0600")
stop()
do {
    let marker = root + "/request-accepted"
    environment["MD_CLIP_TEST_READ_MARKER"] = marker
    let shutdownDeadline = Date().addingTimeInterval(3)
    while FileManager.default.fileExists(atPath: service + "/service.sock") && Date() < shutdownDeadline {
        pause(0.01)
    }
    precondition(!FileManager.default.fileExists(atPath: service + "/service.sock"))
    write(original)
    let previous = prepare()
    precondition(status(previous).pending_valid)
    try! FileManager.default.removeItem(atPath: marker)
    let fd = connectServiceSocket()
    var limit = timeval(tv_sec: 5, tv_usec: 0)
    precondition(setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &limit, socklen_t(MemoryLayout<timeval>.size)) == 0)
    let deadline = Date().addingTimeInterval(5)
    while !FileManager.default.fileExists(atPath: marker) && Date() < deadline { pause(0.01) }
    precondition(FileManager.default.fileExists(atPath: marker), "Undo service has not accepted the next request")
    write([["public.utf8-plain-text": Data("new clipboard fixture".utf8)]])
    let generation = board.changeCount, contents = readRaw()
    sendRequest(["command": "prepare"], to: fd)
    let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
    let header = handle.readData(ofLength: 4)
    precondition(header.count == 4, "Missing response size")
    let size = header.reduce(0) { ($0 << 8) | Int($1) }
    precondition(size > 0 && size < 4096, "Invalid response size")
    let response = try! JSONSerialization.jsonObject(with: handle.readData(ofLength: size)) as! [String: Any]
    precondition(response["status"] as? Int == 0, "prepare rejected the invalidated snapshot")
    let fresh = response["token"] as! String
    precondition(fresh != previous && status(fresh).pending_valid)
    unchanged(generation, contents)
    expect(call(["cancel", fresh]), 0, "discard new request")
    print("PASS: prepare verwirft nach dem Verbindungsaufbau entwerteten Pending-Zustand")
    stop()
    environment.removeValue(forKey: "MD_CLIP_TEST_READ_MARKER")
}
environment["MD_CLIP_TEST_PENDING_TTL"] = "1"
write(original)
let expiringPending = prepare()
precondition(status(expiringPending).pending_valid)
let pendingCount = board.changeCount
pause(1.4)
expect(call(["replace", expiringPending], Data("expired".utf8)), 1, "expired pending snapshot")
unchanged(pendingCount, raw)
precondition(!status(expiringPending).pending_valid)
print("PASS: abgelaufenes prepare schreibt nichts; Status bleibt rein lesend")
stop()
environment.removeValue(forKey: "MD_CLIP_TEST_PENDING_TTL")
environment["MD_CLIP_TEST_TTL"] = "1"
write(original)
replace(prepare())
let expiryCount = board.changeCount, expiryRaw = readRaw()
pause(1.4)
expect(call(["undo"]), 1, "expired undo")
unchanged(expiryCount, expiryRaw)
print("PASS: abgelaufene Sicherung entfernt ohne Clipboard-Schreiben")
write(original)
do {
    let token = prepare()
    let gate = URL(fileURLWithPath: writeFailure)
    let ready = URL(fileURLWithPath: writeFailure + ".ready")
    try! Data("wait".utf8).write(to: gate)
    let replacing = launch(["replace", token], Data("Markdown".utf8))
    let deadline = Date().addingTimeInterval(5)
    while !FileManager.default.fileExists(atPath: ready.path) && Date() < deadline {
        pause(0.01)
    }
    precondition(FileManager.default.fileExists(atPath: ready.path), "Worker did not reach the write gate")
    pause(1.4)
    try! FileManager.default.removeItem(at: gate)
    try! FileManager.default.removeItem(at: ready)
    expect(finish(replacing), 3, "write outlasted the undo deadline")
    precondition(!status().undo_available)
    expect(call(["undo"]), 1, "abgelaufene Sicherung nach langsamem Schreiben")
}
print("PASS: Undo-Frist läuft ab dem Leeren, auch bei verzögertem Schreibfehler")
stop()
environment["MD_CLIP_TEST_WORKER_SECONDS"] = "1"
let delayed = Provider(.delayed)
writeProvider(delayed)
let delayedCount = board.changeCount
let timed = launch(["prepare"])
let started = Date()
expect(finish(timed), 1, "blocking provider deadline")
precondition(delayed.calls > 0 && board.changeCount == delayedCount)
precondition(Date().timeIntervalSince(started) < 6, "Blocking read did not return promptly")
precondition(board.string(forType: .string) == "readable")
let delayedOptional = Provider(.delayed)
writeProvider(delayedOptional)
let delayedOptionalCount = board.changeCount
let timeoutToken = prepareUnsecured()
precondition(delayedOptional.calls > 0 && board.changeCount == delayedOptionalCount)
expect(call(["cancel", timeoutToken]), 0, "cancel unsecured timeout")
let delayedMutation = Provider(.mutateAndDelay)
writeProvider(delayedMutation)
let changedOnTimeout = call(["prepare-optional"])
expect(changedOnTimeout, 1, "ownership changed before capture timed out")
precondition(changedOnTimeout.output.isEmpty)
precondition(delayedMutation.calls > 0 && board.string(forType: .string) == "NEW OWNER")
print("PASS: optionaler Token bei Worker-Zeitlimit nur bei unveränderter Generation")
stop()
pause(0.1)
environment.removeValue(forKey: "MD_CLIP_TEST_WORKER_SECONDS")
environment.removeValue(forKey: "MD_CLIP_TEST_TTL")
let directService = launch(["--serve"])
let socketDeadline = Date().addingTimeInterval(3)
while !FileManager.default.fileExists(atPath: service + "/service.sock") && Date() < socketDeadline { pause(0.02) }
precondition(directService.0.isRunning)
write(original)
replace(prepare())
let signalCount = board.changeCount, signalRaw = readRaw()
let stalled = connectServiceSocket()
pause(0.15)
let signalStarted = ProcessInfo.processInfo.systemUptime
kill(directService.0.processIdentifier, SIGTERM)
expect(finish(directService), 0, "daemon SIGTERM")
close(stalled)
precondition(ProcessInfo.processInfo.systemUptime - signalStarted < 3, "SIGTERM waited for the blocked socket read")
unchanged(signalCount, signalRaw)
expect(call(["undo"]), 1, "SIGTERM discarded RAM snapshot")
precondition(!FileManager.default.fileExists(atPath: service + "/service.sock"))
print("PASS: SIGTERM verwirft RAM-Sicherung und Socket ohne Clipboard-Schreiben")

let unsafe = root + "/unsafe"
try! FileManager.default.createDirectory(atPath: unsafe, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o755])
environment["MD_CLIP_TEST_DIRECTORY"] = unsafe
expect(call(["available"]), 2, "unsafe directory")
expect(call(["prepare"]), 2, "unsafe directory prepare")
expect(call(["prepare-optional"]), 2, "unsafe directory prepare-optional")
let symlink = root + "/linked"
try! FileManager.default.createSymbolicLink(atPath: symlink, withDestinationPath: service)
environment["MD_CLIP_TEST_DIRECTORY"] = symlink
expect(call(["prepare"]), 2, "symlink service directory")
print("PASS: unsicherer Dienstordner und Symlink abgelehnt")
print("Alle privaten macOS-Undo-Tests erfolgreich.")
