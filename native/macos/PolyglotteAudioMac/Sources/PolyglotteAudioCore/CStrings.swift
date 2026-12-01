import Foundation

public enum CStrings {
    /// malloc'ed UTF-8 copy for the C side (freed with `pa_free`), or nil on allocation failure.
    public static func copy(_ text: String) -> UnsafeMutablePointer<CChar>? {
        text.withCString { strdup($0) }
    }

    /// Decodes a C string from the caller (nil for NULL or invalid UTF-8).
    public static func read(_ pointer: UnsafePointer<CChar>?) -> String? {
        guard let pointer else { return nil }
        return String(validatingCString: pointer)
    }
}
