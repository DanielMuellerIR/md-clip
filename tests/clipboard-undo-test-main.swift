import AppKit
import Darwin
import Foundation

@main
struct ClipboardUndoTestMain {
    @MainActor
    static func main() throws {
        let environment = ProcessInfo.processInfo.environment
        let directory =
            try environment["MD_CLIP_TEST_DIRECTORY"] ?? UndoConfiguration.defaultServiceDirectory()
        let name = NSPasteboard.Name(
            environment["MD_CLIP_TEST_PASTEBOARD"] ?? "org.md-clip.test-unused.\(UUID())"
        )
        precondition(name != NSPasteboard.Name.general)
        let gatePath = environment["MD_CLIP_TEST_REPLY_GATE"]
        let writeFailurePath = environment["MD_CLIP_TEST_WRITE_FAILURE"]
        if CommandLine.arguments.dropFirst().first == "--serve",
           let startPath = environment["MD_CLIP_TEST_DAEMON_START"] {
            try? Data(String(getpid()).utf8).write(to: URL(fileURLWithPath: startPath),
                                                   options: [.withoutOverwriting])
        }
        ClipboardUndo.run(
            configuration: UndoConfiguration(
                serviceDirectory: directory,
                pasteboardName: name,
                workerSeconds: Double(environment["MD_CLIP_TEST_WORKER_SECONDS"] ?? "") ?? 24,
                pendingSeconds: Double(environment["MD_CLIP_TEST_PENDING_TTL"] ?? "") ?? 600,
                undoSeconds: Double(environment["MD_CLIP_TEST_TTL"] ?? "") ?? 600,
                beforeServiceRead: environment["MD_CLIP_TEST_READ_MARKER"].map { path in
                    { _ = FileManager.default.createFile(atPath: path, contents: nil) }
                },
                beforeServiceReply: gatePath.map { path in
                    {
                        let files = FileManager.default
                        guard files.fileExists(atPath: path) else { return }
                        precondition(files.createFile(atPath: path + ".ready", contents: nil))
                        let deadline = ProcessInfo.processInfo.systemUptime + 5
                        while files.fileExists(atPath: path) {
                            precondition(ProcessInfo.processInfo.systemUptime < deadline,
                                         "Test did not release the reply gate")
                            usleep(1_000)
                        }
                    }
                },
                writeObjects: writeFailurePath.map { path in
                    { pasteboard, objects in
                        let files = FileManager.default
                        switch try? String(contentsOfFile: path, encoding: .utf8) {
                        case "fail":
                            try! files.removeItem(atPath: path)
                            return false
                        case "exit":
                            try! files.removeItem(atPath: path)
                            _exit(1)
                        case "wait":
                            precondition(files.createFile(atPath: path + ".ready", contents: nil))
                            let deadline = ProcessInfo.processInfo.systemUptime + 5
                            while files.fileExists(atPath: path) {
                                precondition(ProcessInfo.processInfo.systemUptime < deadline,
                                             "Test did not release the write gate")
                                usleep(1_000)
                            }
                            return false
                        default:
                            return pasteboard.writeObjects(objects)
                        }
                    }
                }
            ))
    }
}
