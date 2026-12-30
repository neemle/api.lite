#!/usr/bin/env bash
# A synthetic large host: 100 controllers, 5 actions each, one validated body record per action.
set -euo pipefail
{
  printf 'using Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Wire;\n'
  for c in $(seq 1 100); do
    for a in $(seq 1 5); do
      printf 'public sealed record B%s_%s([property: MaxLength(40)] string Name, [property: Minimum(0), property: Maximum(9)] int Count, string? Note, bool Flag, Guid Id, DateTime When, IReadOnlyList<string> Tags, decimal Price);\n' "$c" "$a"
    done
    printf '[ApiController] public sealed class C%s\n{\n' "$c"
    for a in $(seq 1 5); do
      printf '    [Post("c%s/a%s")] public Task<Outcome<B%s_%s>> A%s(B%s_%s body) => throw new NotImplementedException();\n' "$c" "$a" "$c" "$a" "$a" "$c" "$a"
    done
    printf '}\n'
  done
} > "$1"
