"""Reject partial/stale-looking Unity test runs; allow new project tests.

JUnit XML is the suite verdict. A green, complete document is not failed solely
because the editor process later returned non-zero: GNU timeout (124) after
RunFinished, or editor-only shutdown noise (REST 38000-38100, JobTempAlloc).
Missing XML, missing baseline cases, and real failed cases still fail.
"""
import sys
from collections import Counter
from pathlib import Path
from xml.etree import ElementTree as ET

xml, code = Path(sys.argv[1]), int(sys.argv[2])
if not xml.is_file():
    sys.exit(f'{xml}: missing; Unity exit={code}')
root = ET.parse(xml).getroot()
cases = list(root.iter('test-case'))
seen = Counter(c.get('fullname', '') for c in cases)
expected = Counter(Path(__file__).with_name(xml.stem + '.baseline').read_text().splitlines())
missing = expected - seen
failed = [c for c in cases if c.get('result') != 'Passed']
for c in failed:
    print(c.get('fullname'), c.get('result'), c.findtext('failure/message', '')[:300])
if missing:
    print('Missing baseline:', list(missing))
xml_ok = (
    not missing and not failed and bool(cases)
    and root.get('result') == 'Passed'
    and int(root.get('passed', -1)) == len(cases)
    and int(root.get('total', -1)) == len(cases)
)
if not xml_ok:
    sys.exit(f'{xml}: incomplete or failed suite; Unity exit={code}')
if code in (134, 139) or code < 0:
    sys.exit(f'{xml}: native crash exit={code}; suite XML ignored')
if code:
    print(f'note: Unity exit={code} ignored; suite XML complete')
print(f'{xml.stem}: {len(cases)} passed; +{sum((seen - expected).values())} new')
