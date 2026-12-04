namespace PackCheck;

// One compiler diagnostic as the build prints it: file name, line, column, kind, code and message.
internal sealed record Diag(string File, int Line, int Column, string Kind, string Code, string Text);
