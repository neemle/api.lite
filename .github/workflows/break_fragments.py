import pathlib, re

path = pathlib.Path('tests/Neemle.ApiLite.TestSupport/McpHostSource.cs')
text = path.read_text()
broken = 0
# Raw-string fragments: a member of an undefined type before the closing blank line.
for name in ('Arg', 'Req', 'Opt', 'Run', 'Stamp', 'CallerAudit', 'PatAudit', 'TokenAudit', 'ObjectAudit', 'GuidAudit',
             'Catalogue', 'OutputSchemas', 'Dispatch'):
    start = text.index('internal const string %s = """' % name)
    end = text.index('\n\n        """;', start)
    text = text[:end] + '\n        private UndefinedFragmentType? _broken%s;' % name + text[end:]
    broken += 1
# One-line fragments.
for name in ('ArgHintedLine', 'ArgBareLine'):
    start = text.index('internal const string %s =' % name)
    end = text.index('\\n";', start)
    text = text[:end] + ' private UndefinedFragmentType? _broken%s;' % name + text[end:]
    broken += 1
path.write_text(text)
print('broke', broken, 'fragments')
