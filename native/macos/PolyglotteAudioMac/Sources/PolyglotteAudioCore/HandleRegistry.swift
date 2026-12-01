import Foundation

/// Something a C handle refers to. `close()` is called at most once by the registry and returns
/// PA_OK, PA_CLOSE_DEFERRED or PA_ERR_CLOSE_TIMEOUT.
public protocol PAClosable: AnyObject {
    func close() -> Int32
}

/// Maps opaque C handles to Swift objects.
///
/// Handles are monotonically increasing integers (never reused), so a stale or double close from the
/// .NET side is a harmless no-op instead of a use-after-free. Handles are typed: closing a mic handle
/// through `pa_out_close` finds nothing and does nothing.
public final class HandleRegistry: @unchecked Sendable {
    private let lock = NSLock()
    private var nextID = 1
    private var items: [Int: AnyObject] = [:]

    public init() {}

    public var count: Int {
        lock.lock()
        defer { lock.unlock() }
        return items.count
    }

    /// Registers an object and returns its (non-zero) handle.
    public func insert(_ object: AnyObject) -> Int {
        lock.lock()
        defer { lock.unlock() }
        let id = nextID
        nextID += 1
        items[id] = object
        return id
    }

    public func lookup<T>(_ id: Int, as type: T.Type) -> T? {
        lock.lock()
        defer { lock.unlock() }
        return items[id] as? T
    }

    /// Removes the object only if it has the expected type.
    public func remove<T>(_ id: Int, as type: T.Type) -> T? {
        lock.lock()
        defer { lock.unlock() }
        guard let object = items[id] as? T else { return nil }
        items[id] = nil
        return object
    }

    /// Removes then closes (outside the lock). Idempotent: nil when nothing was closed,
    /// otherwise the object's close result.
    @discardableResult
    public func close<T: PAClosable>(_ id: Int, as type: T.Type) -> Int32? {
        guard let object = remove(id, as: type) else { return nil }
        return object.close()
    }

    public static func pointer(for id: Int) -> UnsafeMutableRawPointer? {
        UnsafeMutableRawPointer(bitPattern: id)
    }

    public static func id(for pointer: UnsafeMutableRawPointer?) -> Int {
        guard let pointer else { return 0 }
        return Int(bitPattern: pointer)
    }
}
