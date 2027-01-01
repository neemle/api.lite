"""APIL-237: prints the lines of the operation call files that have an uncovered condition. Never merged."""
import glob
import sys
import xml.etree.ElementTree as ET

for report in glob.glob(sys.argv[1] + "/**/coverage.cobertura.xml", recursive=True):
    for cls in ET.parse(report).getroot().iter("class"):
        name = cls.get("filename", "")
        if "OperationCall" not in name:
            continue
        for line in cls.iter("line"):
            coverage = line.get("condition-coverage", "")
            partial = line.get("branch", "").lower() == "true" and not coverage.startswith("100%")
            if partial or line.get("hits") == "0":
                print(name, cls.get("name"), line.get("number"), line.get("hits"), coverage)
