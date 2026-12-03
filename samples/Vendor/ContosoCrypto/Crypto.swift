// A stand-in third-party SDK, shipped as a static XCFramework without a privacy manifest.
public enum Crypto {
    public static let version = "1.0.3"

    /// 32-bit FNV-1a.
    public static func checksum(_ bytes: [UInt8]) -> UInt32 {
        var hash: UInt32 = 0x811C9DC5
        for b in bytes {
            hash ^= UInt32(b)
            hash = hash &* 0x0100_0193
        }
        return hash
    }
}
