import SwiftUI
import AppKit
import Foundation
import Darwin

enum ConnectionKind: String, Codable, CaseIterable, Identifiable {
    case ssh = "SSH", rdp = "RDP"
    var id: String { rawValue }
    var defaultPort: Int { self == .ssh ? 22 : 3389 }
}

struct Device: Identifiable, Codable, Equatable {
    var id = UUID()
    var name = ""
    var group = "未分组"
    var kind: ConnectionKind = .ssh
    var host = ""
    var port = 22
    var account = ""
    var identity = ""
    var favorite = false
    var lastConnected: Date?
}

struct DeskError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

enum Connection {
    static func validated(_ original: Device) throws -> Device {
        var d = original
        d.name = d.name.trimmingCharacters(in: .whitespacesAndNewlines)
        d.group = d.group.trimmingCharacters(in: .whitespacesAndNewlines)
        d.host = d.host.trimmingCharacters(in: .whitespacesAndNewlines)
        d.account = d.account.trimmingCharacters(in: .whitespacesAndNewlines)
        if d.group.isEmpty { d.group = "未分组" }
        if d.host.hasPrefix("[") && d.host.hasSuffix("]") {
            d.host = String(d.host.dropFirst().dropLast())
        }
        let safeHost = d.host.range(of: #"^[A-Za-z0-9][A-Za-z0-9.:%_-]*$|^:[A-Fa-f0-9:]+$"#, options: .regularExpression) != nil
        guard !d.name.isEmpty, d.name.count <= 100, d.group.count <= 50,
              safeHost, (1...65535).contains(d.port),
              !d.account.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) }),
              !d.identity.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) })
        else { throw DeskError(message: "请检查设备名称、地址、端口和账号。") }
        if d.kind == .ssh && !d.account.isEmpty &&
            d.account.range(of: #"^[A-Za-z0-9_.-]+$"#, options: .regularExpression) == nil {
            throw DeskError(message: "SSH 账号只能包含字母、数字、下划线、点和连字符。")
        }
        return d
    }

    static func endpoint(_ d: Device) -> String {
        d.host.contains(":") ? "[\(d.host)]:\(d.port)" : "\(d.host):\(d.port)"
    }
    static func args(_ original: Device, sftp: Bool) throws -> [String] {
        let d = try validated(original)
        guard d.kind == .ssh else { throw DeskError(message: "此设备不是 SSH 服务器。") }
        var result = [sftp ? "-P" : "-p", String(d.port)]
        if !d.account.isEmpty {
            result += sftp ? ["-o", "User=\(d.account)"] : ["-l", d.account]
        }
        if !d.identity.isEmpty {
            guard FileManager.default.fileExists(atPath: d.identity) else {
                throw DeskError(message: "找不到指定的 SSH 私钥文件。")
            }
            result += ["-i", d.identity]
        }
        result += ["--", sftp && d.host.contains(":") ? "[\(d.host)]" : d.host]
        return result
    }
    static func quote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\"'\"'") + "'"
    }
    static func command(_ d: Device, sftp: Bool) throws -> String {
        ([sftp ? "/usr/bin/sftp" : "/usr/bin/ssh"] + (try args(d, sftp: sftp))).map(quote).joined(separator: " ")
    }
    static func rdp(_ original: Device) throws -> String {
        let d = try validated(original)
        guard d.kind == .rdp else { throw DeskError(message: "此设备不是 RDP 远程电脑。") }
        return "full address:s:\(endpoint(d))\r\nusername:s:\(d.account)\r\nscreen mode id:i:2\r\nauthentication level:i:2\r\nenablecredsspsupport:i:1\r\nprompt for credentials:i:1\r\n"
    }
}

final class DeviceStore: ObservableObject {
    @Published private(set) var devices: [Device] = []
    @Published var error: String?
    let root: URL
    private var canWrite = true
    var file: URL { root.appendingPathComponent("devices.json") }

    init(root: URL? = nil) {
        self.root = root ?? FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("GlobalDesk", isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: self.root, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            if FileManager.default.fileExists(atPath: file.path) {
                devices = try JSONDecoder().decode([Device].self, from: Data(contentsOf: file))
            }
        } catch {
            canWrite = false
            self.error = "无法读取设备配置；为避免数据丢失，已暂停写入。\(error.localizedDescription)"
        }
    }
    private func persist(_ next: [Device]) throws {
        guard canWrite else { throw DeskError(message: "设备文件不可写，请先修复或备份配置。") }
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(next).write(to: file, options: .atomic)
        devices = next
    }
    func save(_ device: Device) throws {
        let d = try Connection.validated(device)
        var next = devices
        if let i = next.firstIndex(where: { $0.id == d.id }) { next[i] = d } else { next.append(d) }
        try persist(next)
    }
    func remove(_ device: Device) throws { try persist(devices.filter { $0.id != device.id }) }
    func rename(_ old: String, _ name: String) throws {
        let value = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty, value.count <= 50 else { throw DeskError(message: "请输入 1 至 50 个字符的分组名。") }
        try persist(devices.map { d in var updated = d; if d.group == old { updated.group = value }; return updated })
    }
    func opened(_ device: Device) throws {
        var d = device; d.lastConnected = Date(); try save(d)
    }
}

enum Launcher {
    static func launch(_ device: Device, root: URL, sftp: Bool = false) throws {
        let d = try Connection.validated(device)
        let fm = FileManager.default
        let directory = root.appendingPathComponent("connections", isDirectory: true)
        try fm.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        if d.kind == .rdp {
            let url = directory.appendingPathComponent(d.id.uuidString + ".rdp")
            try Data((try Connection.rdp(d)).utf8).write(to: url, options: .atomic)
            guard NSWorkspace.shared.urlForApplication(toOpen: url) != nil,
                  NSWorkspace.shared.open(url) else {
                throw DeskError(message: "未找到 RDP 客户端，请先安装 Microsoft Windows App。")
            }
        } else {
            let url = directory.appendingPathComponent(UUID().uuidString + ".command")
            let script = "#!/bin/sh\nrm -f -- " + Connection.quote(url.path) + "\nexec " + (try Connection.command(d, sftp: sftp)) + "\n"
            try Data(script.utf8).write(to: url, options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
            let terminal = URL(fileURLWithPath: "/System/Applications/Utilities/Terminal.app")
            NSWorkspace.shared.open([url], withApplicationAt: terminal, configuration: NSWorkspace.OpenConfiguration()) { _, error in
                if let error = error {
                    DispatchQueue.main.async {
                        let alert = NSAlert()
                        alert.messageText = "无法打开系统终端"
                        alert.informativeText = error.localizedDescription
                        alert.runModal()
                    }
                    try? fm.removeItem(at: url)
                }
            }
        }
    }
}

struct DeviceEditor: View {
    @Environment(\.dismiss) private var dismiss
    @State var device: Device
    @State private var error: String?
    let save: (Device) throws -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text("设备设置").font(.title2.bold())
            Form {
                Picker("协议", selection: $device.kind) {
                    ForEach(ConnectionKind.allCases) { Text($0.rawValue).tag($0) }
                }.onChange(of: device.kind) { kind in device.port = kind.defaultPort }
                TextField("设备名称", text: $device.name)
                TextField("IP / 主机名", text: $device.host)
                TextField("端口", value: $device.port, format: .number.grouping(.never))
                TextField("登录账号", text: $device.account)
                TextField("分组", text: $device.group)
                if device.kind == .ssh {
                    HStack {
                        TextField("SSH 私钥路径（可选）", text: $device.identity)
                        Button("选择") {
                            let panel = NSOpenPanel()
                            panel.canChooseDirectories = false
                            if panel.runModal() == .OK, let url = panel.url { device.identity = url.path }
                        }
                    }
                }
            }
            Text("密码由系统 SSH 或 Windows App 处理；本预览版不保存密码。")
                .font(.caption).foregroundStyle(.secondary)
            if let error = error { Text(error).foregroundStyle(.red).font(.caption) }
            HStack {
                Spacer()
                Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("保存") {
                    do { try save(device); dismiss() }
                    catch { self.error = error.localizedDescription }
                }.keyboardShortcut(.defaultAction)
            }
        }.padding(26).frame(width: 470)
    }
}

struct Home: View {
    @StateObject var store = DeviceStore()
    @State private var selection: UUID?
    @State private var filter = "全部设备"
    @State private var editing: Device?
    @State private var deleting: Device?
    @State private var renaming = false
    @State private var newGroup = ""
    @State private var oldGroup = ""
    var shown: [Device] {
        switch filter {
        case "全部设备": return store.devices
        case "收藏设备": return store.devices.filter(\.favorite)
        case "最近连接": return store.devices.filter { $0.lastConnected != nil }.sorted { ($0.lastConnected ?? .distantPast) > ($1.lastConnected ?? .distantPast) }
        default: return store.devices.filter { $0.group == filter }
        }
    }
    var groups: [String] { Array(Set(store.devices.map(\.group))).sorted() }
    var selected: Device? { shown.first { $0.id == selection } ?? shown.first }
    func perform(_ action: () throws -> Void) {
        do { try action() } catch { store.error = error.localizedDescription }
    }
    func launch(_ d: Device, sftp: Bool = false) {
        perform { try Launcher.launch(d, root: store.root, sftp: sftp); try store.opened(d) }
    }
    func nav(_ name: String, icon: String, count: Int) -> some View {
        Button { filter = name; selection = nil } label: {
            HStack(spacing: 10) {
                Image(systemName: icon).frame(width: 19)
                Text(name).lineLimit(1)
                Spacer()
                Text("\(count)").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
            }.padding(10).background(filter == name ? Color.accentColor.opacity(0.18) : Color.clear)
                .clipShape(RoundedRectangle(cornerRadius: 8))
        }.buttonStyle(.plain)
    }
    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 10) {
                    Image(systemName: "desktopcomputer").font(.system(size: 25, weight: .semibold)).foregroundStyle(Color.accentColor)
                    Text("GlobalDesk").font(.title2.bold())
                }.padding(.bottom, 24)
                nav("全部设备", icon: "square.grid.2x2", count: store.devices.count)
                nav("收藏设备", icon: "star", count: store.devices.filter(\.favorite).count)
                nav("最近连接", icon: "clock", count: store.devices.filter { $0.lastConnected != nil }.count)
                Divider().padding(.vertical, 10)
                Text("分组").font(.caption).foregroundStyle(.secondary)
                ScrollView {
                    VStack(spacing: 4) {
                        ForEach(groups, id: \.self) { group in
                            nav(group, icon: "folder", count: store.devices.filter { $0.group == group }.count)
                                .contextMenu {
                                    Button("重命名分组") { oldGroup = group; newGroup = group; renaming = true }
                                }
                        }
                    }
                }
                Spacer()
                Text("macOS · Preview 0.1").font(.caption).foregroundStyle(.secondary)
            }.padding(20).frame(width: 220).background(.regularMaterial)
            Divider()
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(filter == "全部设备" ? "我的设备" : filter).font(.largeTitle.bold())
                        Text("管理远程电脑与服务器").foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button { var d = Device(); if groups.contains(filter) { d.group = filter }; editing = d } label: {
                        Label("新建设备", systemImage: "plus")
                    }.controlSize(.large).buttonStyle(.borderedProminent)
                }
                if shown.isEmpty {
                    Spacer()
                    VStack(spacing: 10) {
                        Image(systemName: "desktopcomputer").font(.system(size: 46)).foregroundStyle(.secondary)
                        Text("暂无设备").font(.title2)
                        Text("点击新建设备添加 SSH 或 RDP 连接").foregroundStyle(.secondary)
                    }.frame(maxWidth: .infinity)
                    Spacer()
                } else {
                    ScrollView {
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 210), spacing: 12)], spacing: 12) {
                            ForEach(shown) { d in
                                VStack(alignment: .leading, spacing: 12) {
                                    HStack {
                                        Image(systemName: d.kind == .ssh ? "terminal" : "desktopcomputer").font(.title2).foregroundStyle(Color.accentColor)
                                        Spacer()
                                        Button {
                                            var updated = d; updated.favorite.toggle(); perform { try store.save(updated) }
                                        } label: { Image(systemName: d.favorite ? "star.fill" : "star") }.buttonStyle(.plain)
                                    }
                                    Text(d.name).font(.headline).lineLimit(1)
                                    Text(Connection.endpoint(d)).font(.system(.caption, design: .monospaced)).lineLimit(1).foregroundStyle(.secondary)
                                    Text(d.kind.rawValue).font(.caption.bold()).foregroundStyle(Color.accentColor)
                                }.padding(16).frame(maxWidth: .infinity, alignment: .leading)
                                    .background(RoundedRectangle(cornerRadius: 12).fill(Color.primary.opacity(0.045)))
                                    .overlay(RoundedRectangle(cornerRadius: 12).stroke(selected?.id == d.id ? Color.accentColor : Color.primary.opacity(0.08), lineWidth: 1.5))
                                    .contentShape(Rectangle()).onTapGesture(count: 2) { selection = d.id; launch(d) }
                                    .onTapGesture { selection = d.id }
                            }
                        }.padding(2)
                    }
                }
            }.padding(24).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            Divider()
            VStack(alignment: .leading, spacing: 18) {
                if let d = selected {
                    Text(d.name).font(.title2.bold())
                    Text(d.kind.rawValue).font(.caption.bold()).foregroundStyle(Color.accentColor)
                    detail("地址", d.host)
                    detail("端口", String(d.port))
                    detail("账号", d.account.isEmpty ? "系统默认" : d.account)
                    detail("分组", d.group)
                    Button { launch(d) } label: { Label(d.kind == .ssh ? "打开 SSH" : "打开远程桌面", systemImage: "arrow.up.right.square").frame(maxWidth: .infinity) }
                        .buttonStyle(.borderedProminent).controlSize(.large)
                    if d.kind == .ssh {
                        Button { launch(d, sftp: true) } label: { Label("SFTP 文件传输", systemImage: "folder").frame(maxWidth: .infinity) }
                    }
                    Button { editing = d } label: { Label("编辑设备", systemImage: "pencil").frame(maxWidth: .infinity) }
                    Button(role: .destructive) { deleting = d } label: { Label("删除设备", systemImage: "trash").frame(maxWidth: .infinity) }
                } else { Text("设备详情").font(.headline); Text("选择或新建一台设备。").foregroundStyle(.secondary) }
                Spacer()
                Text("连接由 macOS 系统终端或 Microsoft Windows App 打开。").font(.caption).foregroundStyle(.secondary)
            }.padding(24).frame(width: 255, alignment: .topLeading).background(.regularMaterial)
        }
        .frame(minWidth: 940, minHeight: 600)
        .sheet(item: $editing) { d in DeviceEditor(device: d) { updated in try store.save(updated); selection = updated.id; filter = "全部设备" } }
        .alert("GlobalDesk", isPresented: Binding(get: { store.error != nil }, set: { if !$0 { store.error = nil } })) {
            Button("确定") { store.error = nil }
        } message: { Text(store.error ?? "") }
        .confirmationDialog("删除设备？", isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }), titleVisibility: .visible) {
            Button("删除", role: .destructive) { if let d = deleting { perform { try store.remove(d) }; selection = nil }; deleting = nil }
            Button("取消", role: .cancel) { deleting = nil }
        }
        .sheet(isPresented: $renaming) {
            VStack(alignment: .leading, spacing: 15) {
                Text("重命名分组").font(.headline)
                TextField("分组名称", text: $newGroup)
                HStack {
                    Spacer()
                    Button("取消") { renaming = false }
                    Button("保存") { perform { try store.rename(oldGroup, newGroup); filter = newGroup }; renaming = false }
                        .keyboardShortcut(.defaultAction)
                }
            }.padding(24).frame(width: 350)
        }
    }
    func detail(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label).font(.caption).foregroundStyle(.secondary)
            Text(value).textSelection(.enabled).lineLimit(3)
            Divider()
        }
    }
}

enum SelfTest {
    static func check(_ condition: Bool, _ message: String) throws {
        if !condition { throw DeskError(message: message) }; print("PASS \(message)")
    }
    static func run() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = DeviceStore(root: root)
        var d = Device(name: "Test VPS", group: "Test", host: "127.0.0.1", port: 2222, account: "demo")
        try store.save(d)
        try check(DeviceStore(root: root).devices == [d], "device survives reload")
        d.port = 2223; try store.save(d); try store.rename("Test", "Renamed")
        let loaded = DeviceStore(root: root).devices[0]
        try check(loaded.port == 2223 && loaded.group == "Renamed" && loaded.id == d.id, "port edit and group rename persist")
        let args = try Connection.args(loaded, sftp: false)
        try check(args == ["-p", "2223", "-l", "demo", "--", "127.0.0.1"], "SSH argument assembly")
        let probe = Process(); probe.executableURL = URL(fileURLWithPath: "/usr/bin/ssh"); probe.arguments = ["-G"] + args
        let output = Pipe(); probe.standardOutput = output
        try probe.run(); let text = String(decoding: output.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self); probe.waitUntilExit()
        try check(probe.terminationStatus == 0 && text.contains("port 2223") && text.contains("user demo"), "system OpenSSH parses chosen endpoint")
        let sftpArgs = try Connection.args(loaded, sftp: true)
        try check(sftpArgs == ["-P", "2223", "-o", "User=demo", "--", "127.0.0.1"], "SFTP argument assembly")
        d.kind = .rdp; d.port = 3389; d.host = "2001:db8::1"
        let rdp = try Connection.rdp(d)
        try check(rdp.contains("full address:s:[2001:db8::1]:3389") && !rdp.contains("password"), "RDP export contains endpoint without password")
        var bad = d; bad.host = "host\nusername:s:other"
        do { _ = try Connection.rdp(bad); throw DeskError(message: "unsafe host accepted") }
        catch let error as DeskError { try check(error.message != "unsafe host accepted", "RDP rejects line injection") }
        try check(Connection.quote("a'b") == "'a'\"'\"'b'", "shell quoting handles apostrophe")
        try store.remove(loaded); try check(DeviceStore(root: root).devices.isEmpty, "device deletion persists")
    }
}

@main
struct GlobalDeskMac: App {
    init() {
        if CommandLine.arguments.contains("--self-test") {
            do { try SelfTest.run(); exit(0) }
            catch { fputs("FAIL: \(error.localizedDescription)\n", stderr); exit(1) }
        }
    }
    var body: some Scene {
        WindowGroup("GlobalDesk") {
            Home().onAppear {
                if let i = CommandLine.arguments.firstIndex(of: "--ui-smoke"), CommandLine.arguments.count > i + 1 {
                    let path = CommandLine.arguments[i + 1]
                    DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
                        do { try Data("GlobalDesk window appeared".utf8).write(to: URL(fileURLWithPath: path), options: .atomic) }
                        catch { fputs("UI smoke failed\n", stderr) }
                        NSApp.terminate(nil)
                    }
                }
            }
        }.defaultSize(width: 1100, height: 700)
    }
}
