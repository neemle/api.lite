namespace PackCheck;

// Thrown by ConsumerKit.Build when its deadline ends: the matrix stops there (a build that hangs says the host, the feed or
// the compiler is stuck, and every later consumer would wait as long) and reports it as a failure of the run.
internal sealed class ConsumerBuildDeadline(string message) : Exception(message);
