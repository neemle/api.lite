# THROWAWAY (APIL-213). "throw": fail any compilation whose source holds the broken-fragment marker.
# "compare <out>": judge, per test, the trx files of the three variants.
import collections
import pathlib
import sys
import xml.etree.ElementTree as ET

NS = '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}'


def throw():
    harness = pathlib.Path('tests/Neemle.ApiLite.TestSupport/GeneratorCompileHarness.cs')
    text = harness.read_text(encoding='utf-8-sig')
    anchor = '        if (Checked.TryGetValue(fixture, out _)) return;\n'
    assert text.count(anchor) == 1
    text = text.replace(anchor, '''        if (fixture.SyntaxTrees.Any(t => t.ToString().Contains("UndefinedFragmentType", StringComparison.Ordinal)))
            throw new InvalidOperationException("QA: a broken fragment was compiled");
''' + anchor)
    harness.write_text(text)


def results(folder, project):
    found = collections.defaultdict(collections.Counter)
    tree = ET.parse(folder / (project + '.trx'))
    for row in tree.iter(NS + 'UnitTestResult'):
        found[row.get('testName')][row.get('outcome')] += 1
    return found


def total(found, outcome):
    return sum(c[outcome] for c in found.values())


def compare(out):
    bad = 0
    for project in ('unit', 'integration'):
        head, broken, thrown = (results(out / v, project) for v in ('head', 'broken', 'thrown'))
        for name, found in (('head', head), ('broken', broken), ('thrown', thrown)):
            print(project, name, 'results', sum(sum(c.values()) for c in found.values()),
                  'passed', total(found, 'Passed'), 'failed', total(found, 'Failed'))
        for name in sorted(n for n in head if head[n]['Failed']):
            print('HEAD-FAILED', project, name)
            bad += 1
        for name in sorted(thrown):
            missing = thrown[name]['Failed'] - broken.get(name, collections.Counter())['Failed']
            if missing > 0:
                print('PASSES-ON-BROKEN', project, missing, name)
                bad += 1
        for name in sorted(set(thrown) ^ set(broken)):
            print('NAME-ONLY-ONE-SIDE', project, name[:200])
    print('violations', bad)


if sys.argv[1] == 'throw':
    throw()
else:
    compare(pathlib.Path(sys.argv[2]))
