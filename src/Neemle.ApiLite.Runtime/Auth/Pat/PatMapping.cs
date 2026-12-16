namespace Neemle.ApiLite;

public readonly record struct PatMapping<TPat>(string Subject, TPat Pat);
