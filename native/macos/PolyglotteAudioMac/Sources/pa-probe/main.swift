// pa-probe: harmless diagnostics for libPolyglotteAudioMac. It never opens the microphone,
// never starts a process tap and never plays audio, so it is safe to run over ssh.
//
//   pa-probe                         device list (pa_devices_json), pretty-printed
//   pa-probe --tap-dry-run PREFIX    audio processes and which ones a tap on PREFIX would capture
//   pa-probe --permissions           microphone and audio-capture permission status (no prompt)
//   pa-probe --listener-selftest [N] add/remove a Core Audio property listener N times (default 100)
import Foundation
import PolyglotteAudioCore
import PolyglotteAudioMac

func takeString(_ pointer: UnsafeMutablePointer<CChar>?) -> String {
    guard let pointer else { return "" }
    defer { pa_free(pointer) }
    return String(cString: pointer)
}

func pretty(_ json: String) -> String {
    guard let data = json.data(using: .utf8),
          let object = try? JSONSerialization.jsonObject(with: data),
          let output = try? JSONSerialization.data(withJSONObject: object, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]),
          let text = String(data: output, encoding: .utf8) else { return json }
    return text
}

func permissionName(_ raw: Int32) -> String {
    switch PAPermission(rawValue: raw) {
    case .authorized: return "authorized"
    case .denied: return "denied"
    default: return "unknown"
    }
}

let arguments = Array(CommandLine.arguments.dropFirst())
switch arguments.first {
case nil, "--devices":
    print(pretty(takeString(pa_devices_json())))
case "--tap-dry-run":
    let prefix = arguments.count > 1 ? arguments[1] : "com.hnc.Discord"
    let json = prefix.withCString { takeString(pa_tap_dry_run_json($0)) }
    print(pretty(json))
    if let data = json.data(using: .utf8), let report = try? JSONDecoder().decode(TapDryRunReport.self, from: data) {
        let matched = report.processes.filter(\.matched)
        print("\n\(matched.count) of \(report.processes.count) audio process object(s) match \"\(prefix)\":")
        for entry in matched {
            print("  object \(entry.process.objectID)  pid \(entry.process.pid)  \(entry.process.bundleID ?? "-")  [\(entry.reason?.rawValue ?? "")]")
        }
        print("audio capture permission: \(report.permission)")
    }
case "--permissions":
    print("microphone: \(permissionName(pa_mic_permission_status()))")
    print("audio capture (process tap): \(permissionName(pa_tap_permission_status()))")
case "--listener-selftest":
    let iterations = arguments.count > 1 ? Int(arguments[1]) ?? 100 : 100
    let report = ListenerSelfTest.run(iterations: iterations)
    print(pretty(DeviceList.encode(report)))
    print(report.passed ? "listener self-test: PASS" : "listener self-test: FAIL")
    if !report.passed { exit(1) }
case "--abi-version":
    print(pa_abi_version())
default:
    FileHandle.standardError.write(Data("usage: pa-probe [--devices | --tap-dry-run PREFIX | --permissions | --listener-selftest [N] | --abi-version]\n".utf8))
    exit(2)
}
