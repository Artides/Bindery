// Bindery core — message envelope (§5.1). JSON UTF-8:
//   {"v":1,"t":"req","id":42,"svc":"contoso.payments/payment","m":"pay","p":{...}}

import Foundation

enum EnvelopeType: String, Decodable {
    case req, call, res, cancel, evt, end
}

struct EnvelopeError: Codable {
    var code: String
    var message: String
    var details: [String: String]?
}

struct EnvelopeHeader: Decodable {
    var v: Int
    var t: EnvelopeType
    var id: Int64
    var svc: String?
    var m: String?
    var s: String?
    var e: EnvelopeError?
}

struct PayloadEnvelope<P: Decodable>: Decodable {
    var p: P
}

enum EnvelopeWriter {
    static let protocolVersion = 1

    static func request(id: Int64, service: String, method: String, payload: Data) -> Data {
        var d = header("req", id)
        d.append(#","svc":"#.data(using: .utf8)!)
        d.append(jsonString(service))
        d.append(#","m":"#.data(using: .utf8)!)
        d.append(jsonString(method))
        d.append(#","p":"#.data(using: .utf8)!)
        d.append(payload)
        d.append(0x7D) // }
        return d
    }

    static func ok(id: Int64, payload: Data?) -> Data {
        var d = header("res", id)
        d.append(#","s":"ok""#.data(using: .utf8)!)
        if let payload {
            d.append(#","p":"#.data(using: .utf8)!)
            d.append(payload)
        }
        d.append(0x7D)
        return d
    }

    static func status(_ kind: String, id: Int64, status: String, error: EnvelopeError? = nil) -> Data {
        var d = header(kind, id)
        d.append(#","s":"#.data(using: .utf8)!)
        d.append(jsonString(status))
        if let error, let e = try? JSONEncoder().encode(error) {
            d.append(#","e":"#.data(using: .utf8)!)
            d.append(e)
        }
        d.append(0x7D)
        return d
    }

    static func event(id: Int64, payload: Data) -> Data {
        var d = header("evt", id)
        d.append(#","p":"#.data(using: .utf8)!)
        d.append(payload)
        d.append(0x7D)
        return d
    }

    static func cancel(id: Int64) -> Data {
        var d = header("cancel", id)
        d.append(0x7D)
        return d
    }

    private static func header(_ type: String, _ id: Int64) -> Data {
        Data(#"{"v":\#(protocolVersion),"t":"\#(type)","id":\#(id)"#.utf8)
    }

    private static func jsonString(_ s: String) -> Data {
        (try? JSONEncoder().encode(s)) ?? Data("\"\"".utf8)
    }
}
