import Foundation

/// Binary frame layout: `[uint32 BE header length][UTF-8 envelope JSON][payload]`.
/// The header envelope's body is a `FrameBody` carrying `payloadSha256`.
/// The desktop rejects headers > 64 KiB and whole messages > 64 MiB.
public enum BinaryFrame {
    public static let maxHeaderBytes = 64 * 1024
    public static let maxMessageBytes = 64 * 1024 * 1024

    public static func pack(header: Envelope, payload: Data) throws -> Data {
        let h = try header.serialized()
        guard h.count <= maxHeaderBytes else { throw ProtocolError.malformed("frame header too large") }
        guard 4 + h.count + payload.count <= maxMessageBytes else { throw ProtocolError.malformed("frame too large") }
        var out = Data(capacity: 4 + h.count + payload.count)
        let len = UInt32(h.count)
        out.append(contentsOf: [UInt8(len >> 24 & 0xff), UInt8(len >> 16 & 0xff), UInt8(len >> 8 & 0xff), UInt8(len & 0xff)])
        out.append(h)
        out.append(payload)
        return out
    }

    public static func unpack(_ data: Data) throws -> (header: Envelope, payload: Data) {
        let bytes = [UInt8](data.prefix(4))
        guard bytes.count == 4 else { throw ProtocolError.malformed("binary frame too short") }
        let len = Int(bytes[0]) << 24 | Int(bytes[1]) << 16 | Int(bytes[2]) << 8 | Int(bytes[3])
        guard len <= maxHeaderBytes, 4 + len <= data.count else { throw ProtocolError.malformed("invalid binary header length") }
        let start = data.startIndex
        let header = try Envelope.parse(data.subdata(in: (start + 4)..<(start + 4 + len)))
        let payload = data.subdata(in: (start + 4 + len)..<data.endIndex)
        return (header, payload)
    }

    /// Builds a signed binary frame: computes payloadSha256, fills it into the body, signs the header.
    public static func makeSigned(body: FrameBody, payload: Data, seq: Int64, dev: String, key: Data, ts: Int64 = Envelope.nowMs()) throws -> Data {
        var fb = body
        fb.payloadSha256 = LinkCrypto.sha256Hex(payload)
        var env = try Envelope.create(type: MsgType.frame, seq: seq, dev: dev, body: fb, ts: ts)
        LinkCrypto.sign(&env, key: key)
        return try pack(header: env, payload: payload)
    }
}

/// Pixel packing helpers for measurement payloads.
public enum PixelPacking {
    /// Little-endian uint16 payload, row-major, no padding (desktop `gray16le_linear`).
    public static func gray16LE(_ values: [UInt16]) -> Data {
        var out = Data(count: values.count * 2)
        out.withUnsafeMutableBytes { raw in
            let p = raw.bindMemory(to: UInt8.self)
            for (i, v) in values.enumerated() {
                p[2 * i] = UInt8(v & 0xff)
                p[2 * i + 1] = UInt8(v >> 8)
            }
        }
        return out
    }

    /// Copies a strided 8-bit plane into a tightly packed buffer (desktop `gray8_srgb`).
    public static func packPlane(base: UnsafeRawPointer, width: Int, height: Int, bytesPerRow: Int) -> Data {
        var out = Data(count: width * height)
        out.withUnsafeMutableBytes { dst in
            guard let d = dst.baseAddress else { return }
            for y in 0..<height {
                memcpy(d + y * width, base + y * bytesPerRow, width)
            }
        }
        return out
    }
}
