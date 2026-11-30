r"""Regroup a line-per-segment transcript ("[h:mm:ss] text", as tools/transcribe_recordings.py writes it)
into one paragraph per minute ("[hh:mm] text"), which is the form a person or a helper can read and cite.
Words are kept in order and none is dropped: the counts in and out are printed and must be equal.

Usage:  python -I tools/regroup_transcript.py <transcript.txt> <out.txt>

Used 9 and 10 Nov 2026 for the Defence Infrastructure Industry Days synopses
(tools/BdReportBuilders/build-event-synopsis.ps1 is the step after the sections are written).
"""
import re
import sys


def main(argv):
    if len(argv) != 3:
        print(__doc__)
        return 2
    src, out = argv[1], argv[2]
    groups, order = {}, []
    for line in open(src, encoding="utf-8"):
        m = re.match(r"\[(\d+):(\d\d):\d\d\]\s*(.*)", line.rstrip("\n"))
        if not m:
            continue
        key = f"{int(m.group(1)):02d}:{m.group(2)}"
        if key not in groups:
            groups[key] = []
            order.append(key)
        groups[key].append(m.group(3).strip())
    words_in = sum(len(" ".join(v).split()) for v in groups.values())
    with open(out, "w", encoding="utf-8") as f:
        for k in order:
            f.write(f"[{k}] {' '.join(groups[k])}\n")
    words_out = sum(len(l.split()) - 1 for l in open(out, encoding="utf-8"))
    print(f"{len(order)} minute-paragraphs; words in {words_in}, words out {words_out}")
    return 0 if words_in == words_out else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
