# Changelog

## 0.1.0-pre.9

- Neemle.JsonLite 0.1.0-pre.4: a `DateOnly`, `TimeOnly` or `TimeSpan` member of a request body, an `Outcome<T>` value, an
  `[McpEnvelope]` or any other codec root is read and written as the string System.Text.Json reads and writes
  (`yyyy-MM-dd`, `HH:mm:ss[.fffffff]`, `[-][d.]hh:mm:ss[.fffffff]`), and a malformed one is answered 400 as on the
  System.Text.Json context path. With 0.1.0-pre.8 such a body was refused on the json.lite path.
