import Foundation

/// A release version such as v1.2.3 or 1.3.0-beta.2, ordered the way Semantic Versioning orders them.
struct AppVersion: Comparable, Sendable, CustomStringConvertible {
    /// The version without a leading "v".
    let text: String
    private let numbers: [Int]
    private let pre: [String]

    init?(_ tag: String) {
        var text = tag.trimmingCharacters(in: .whitespaces)
        if let first = text.first, first == "v" || first == "V" { text.removeFirst() }

        let core = text.split(separator: "+", maxSplits: 1, omittingEmptySubsequences: false).first ?? ""
        let parts = core.split(separator: "-", maxSplits: 1, omittingEmptySubsequences: false)
        guard let main = parts.first else { return nil }
        let numbers = main.split(separator: ".", omittingEmptySubsequences: false).map(Self.number)
        guard (1...4).contains(numbers.count), !numbers.contains(nil) else { return nil }
        let pre = parts.count == 2 ? parts[1].split(separator: ".", omittingEmptySubsequences: false).map(String.init) : []
        guard !pre.contains("") else { return nil }

        self.text = text
        self.numbers = numbers.compactMap(\.self) + Array(repeating: 0, count: 4 - numbers.count)
        self.pre = pre
    }

    var description: String { text }

    static func == (left: Self, right: Self) -> Bool { !(left < right) && !(right < left) }

    static func < (left: Self, right: Self) -> Bool {
        if left.numbers != right.numbers { return left.numbers.lexicographicallyPrecedes(right.numbers) }
        // 1.3.0-beta.1 comes before the finished 1.3.0.
        if left.pre.isEmpty || right.pre.isEmpty { return !left.pre.isEmpty && right.pre.isEmpty }

        for (a, b) in zip(left.pre, right.pre) where a != b {
            switch (number(a), number(b)) {
            case let (x?, y?): if x != y { return x < y }
            case (.some, nil): return true
            case (nil, .some): return false
            case (nil, nil): return a < b
            }
        }
        return left.pre.count < right.pre.count
    }

    /// Only plain digits, because Int() would accept "+1" too.
    private static func number(_ text: some StringProtocol) -> Int? {
        text.utf8.allSatisfy { (48...57).contains($0) } ? Int(text) : nil
    }
}
