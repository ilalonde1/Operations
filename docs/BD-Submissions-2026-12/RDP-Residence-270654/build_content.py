"""Fill Group2's 'Subconsultant - Content Template.docx' with KOR's content for RDP RFSQ 270654.

Reads source/Subconsultant - Content Template.docx (as received from Group2, 30 Nov 2026) and writes
'KOR Structural - Subconsultant Content - RDP Residence 270654.docx' beside this script.
Every statement below is traced in claims-ledger.md. Board row 9104.
Run: python -I build_content.py
"""
import copy
import os
import sys

import docx
from docx.enum.text import WD_COLOR_INDEX

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "source", "Subconsultant - Content Template.docx")
OUT = os.path.join(HERE, "KOR Structural - Subconsultant Content - RDP Residence 270654.docx")

APEGA_LINE = ("Registered in British Columbia (EGBC). Engineering for this project in Alberta is carried out under "
              "KOR Structural's APEGA Permit to Practice No. 13755.")

PROFILE = {
    3: ("KOR Structural (\"KOR\") is a structural engineering firm headquartered in Vancouver, BC, serving Vancouver, "
        "the Okanagan, Vancouver Island, Alberta and the United States. For more than 25 years KOR has provided "
        "structural consultation, design and field review on over 2,000 projects in Canada and the United States, "
        "from wood-frame and prefabricated modular housing to concrete towers of more than 60 storeys. KOR holds "
        "APEGA Permit to Practice No. 13755 (active since 2017) and EGBC Permit to Practice No. 1000378, and is an "
        "EGBC Accredited Employer."),
    5: ("KOR is a specialist structural engineer to developers, builders and architects in Western Canada's "
        "multi-residential market. Our work covers high-rise concrete, mid-rise wood-frame, structural steel and "
        "prefabricated modular construction. KOR has been structural engineer on a series of Emerge's modular "
        "projects, including "
        "the 19-storey modular tower at The Scene in Langford, BC, and has designed residential towers in Alberta "
        "such as The Royal, a 34-storey tower at Mount Royal Village in Calgary."),
    7: ("Our aim is to make the design team's vision structurally possible while being a reliable, responsive "
        "partner at every stage. We design for the builder: efficient, buildable structure, developed with the "
        "contractor and trades from the start so that cost, schedule and constructability are settled in the "
        "design rather than on site. That is why KOR works well in design-build, where the structural engineer "
        "works to the team's price and programme."),
    9: "KOR Structural is a privately held firm that has operated continuously for more than 25 years.",
}

SUSTAINABLE = [
    "First Place, Vancouver, BC | LEED Gold (certified 2015)",
    "West Pender Place, Vancouver, BC | LEED Silver",
    "One Burrard Place, Vancouver, BC | LEED Gold",
]

PEOPLE = [
    {
        "name": "Rory Beirne",
        "title": "Principal, Senior Structural Engineer - proposed Structural Lead",
        "years": "19 (since 2007)",
        "cred": ["M.Eng., P.Eng., Struct.Eng., CEng, MIStructE", APEGA_LINE],
        "bio": ("Rory is a Principal and Senior Structural Engineer who leads KOR's Vancouver Island office. He "
                "joined KOR in 2013 and became a Principal in 2020. Before engineering in Canada he worked as a "
                "site superintendent and as a carpenter and foreman, and he brings that builder's view to design: "
                "simple, efficient solutions worked out with the contractor. Rory leads KOR's modular and "
                "prefabricated work, including a series of projects with Emerge, and has more than a decade of high-rise "
                "experience in reinforced concrete and modular steel. He serves on EGBC's Structural Practice and "
                "Competence Advisory Group and on the IStructE Seismic and Dynamic Events Panel."),
        "role": ("Structural Lead. Rory is accountable for the structural design and its coordination with Group2, "
                 "Emerge and the trades. He sets the structural system with the team at concept, steers it through "
                 "design development and the stipulated-price proposal, and leads construction-phase review. He "
                 "brings KOR's modular and prefabricated experience with Emerge to the project's schedule and cost "
                 "goals, and to RDP's applied-research initiative where it involves the structure."),
        "edu": ["M.Eng., Structural Engineering with Architecture, University College Dublin, 2009",
                "B.Sc., Structural Engineering with Architecture, University College Dublin, 2007"],
        "mem": ["Engineers and Geoscientists British Columbia (EGBC)",
                "The Institution of Structural Engineers (IStructE)",
                "Structural Engineers Association of British Columbia (SEABC)",
                "Urban Development Institute (UDI)",
                "Council on Tall Buildings and Urban Habitat (CTBUH)"],
        "kp1": "The Scene (Langford Central), 2745 Scafe Road, Langford, BC",
        "kp1d": ("Two residential towers: a 24-storey concrete tower and a 19-storey tower built from prefabricated "
                 "modules, delivered with Emerge (modular) for Evantra Developments, with NSDA Architects. Rory is "
                 "KOR's Principal and project manager, leading the structural design of the concrete and modular "
                 "systems and their coordination with the module manufacturer."),
        "kp2": "The Royal, Mount Royal Village, Calgary, AB",
        "kp2d": ("A 34-storey residential tower of more than 220 homes over a grocery-anchored retail base, for "
                 "Embassy Bosa with Buttjes Architecture, completed in 2019. Rory was KOR's project manager for the "
                 "structural design."),
        "list": ["Plaza Hotel (modular), Victoria, BC",
                 "3584 East Boulevard (modular, Emerge), Vancouver, BC",
                 "3663 West 48th Avenue (modular, Emerge), Vancouver, BC",
                 "Prefabricated Residences at Saanich Ridge Estates, Saanich, BC",
                 "4742 50 Street, Red Deer, AB",
                 "Parkside at Waterfront, Calgary, AB",
                 "Legion Veterans Village, Surrey, BC",
                 "University District, Surrey, BC",
                 "Claridge House, Vancouver, BC"],
    },
    {
        "name": "Islam Shabana",
        "title": "Regional Manager, Alberta; Senior Structural Engineer - proposed Structural Engineer",
        "years": "10+",
        "cred": ["Ph.D., P.Eng.", APEGA_LINE],
        "bio": ("Islam is KOR's Regional Manager for Alberta, based in Alberta, and a Senior Structural Engineer "
                "with more than a decade of experience designing high-rise residential, mixed-use and institutional "
                "buildings in Alberta, British Columbia, Ontario and internationally. His Alberta work includes the "
                "$300 million P3 Bundle 5 schools in Edmonton and Calgary, the Good Samaritan extended-care facility "
                "in Edmonton and residential towers in Edmonton and St. Albert. He holds a Ph.D. in seismic "
                "engineering, publishes in the ACI Structural Journal and Engineering Structures, and sits on the "
                "technical committee of the Los Angeles Tall Buildings Structural Design Council."),
        "role": ("Structural Engineer and KOR's Alberta lead. As the team's local structural contact, Islam attends "
                 "design and site meetings in Red Deer, leads the day-to-day structural analysis, design and "
                 "drawings, and coordinates the structure with the architectural, mechanical and building-envelope "
                 "design needed for the Net-Zero and LEED goals. During construction he leads field review and "
                 "answers site questions."),
        "edu": ["Ph.D., University of Sherbrooke (QC), 2021",
                "M.Sc., Ain Shams University (Egypt), 2018"],
        "mem": ["Engineers and Geoscientists British Columbia (EGBC)",
                "Structural Engineers Association of British Columbia (SEABC)",
                "Los Angeles Tall Buildings Structural Design Council (LATBSDC), Technical Committee",
                "Urban Development Institute (UDI)"],
        "kp1": "P3 Bundle 5 Schools, Edmonton and Calgary, AB (with a previous firm)",
        "kp1d": ("Five new schools for 5,550 students for the Government of Alberta, delivered as a public-private "
                 "partnership managed by EllisDon, with a total value of $300 million. Islam was part of the "
                 "structural design team with his previous firm."),
        "kp2": "Heather Lands Parcel B, Vancouver, BC",
        "kp2d": ("Three mixed-use towers of 24, 20 and 14 storeys over a shared four-storey parkade, for Aquilini "
                 "Investments with GBL Architects. Islam is a senior engineer on KOR's structural design team."),
        "list": ["Good Samaritan extended-care facility (8 storeys), Edmonton, AB (previous firm)",
                 "Falcon Tower 1 (30 storeys), Edmonton, AB (previous firm)",
                 "Riverbank Landing 2 (14 storeys), St. Albert, AB (previous firm)",
                 "Exeter Hall, Wesbrook Place (UBC Lot 26), Vancouver, BC",
                 "The Dalton, Coronation Heights Tower 1 (46 storeys), Coquitlam, BC",
                 "Sky Living (32 storeys), Surrey, BC",
                 "5696 Alberta Street (13 storeys), Vancouver, BC",
                 "1650 N Hotel Circle hotel (13 storeys), San Diego, CA",
                 "Universities of Canada in Egypt campus, New Administrative Capital, Egypt (previous firm)"],
    },
]


def set_lines(container, lines, highlight_from=None):
    """Replace the text of a cell (or paragraph list) with lines, one paragraph each, keeping the first
    paragraph's style and its first run's formatting. Lines at index >= highlight_from are highlighted yellow."""
    paras = container.paragraphs
    first = paras[0]
    for p in paras[1:]:
        p._element.getparent().remove(p._element)
    proto_rpr = copy.deepcopy(first.runs[0]._element.rPr) if first.runs and first.runs[0]._element.rPr is not None else None
    for r in list(first.runs):
        r._element.getparent().remove(r._element)
    cur = first
    for i, line in enumerate(lines):
        if i > 0:
            new_p = copy.deepcopy(first._element)
            for r in new_p.findall(docx.oxml.ns.qn("w:r")):
                new_p.remove(r)
            cur._element.addnext(new_p)
            cur = docx.text.paragraph.Paragraph(new_p, first._parent)
        run = cur.add_run(line)
        if proto_rpr is not None:
            run._element.insert(0, copy.deepcopy(proto_rpr))
        if highlight_from is not None and i >= highlight_from:
            run.font.highlight_color = WD_COLOR_INDEX.YELLOW


def value_cell(row):
    """The wide value cell of a row (label is cell 0; cells 1-3 are one merged cell)."""
    return row.cells[1]


def main():
    d = docx.Document(SRC)
    paras = d.paragraphs
    assert paras[0].text == "Corporate Profile", paras[0].text
    for idx, text in PROFILE.items():
        assert paras[idx].text.strip().lower() == "xx", (idx, paras[idx].text)
        p = paras[idx]
        rpr = copy.deepcopy(p.runs[0]._element.rPr) if p.runs and p.runs[0]._element.rPr is not None else None
        for r in list(p.runs):
            r._element.getparent().remove(r._element)
        run = p.add_run(text)
        if rpr is not None:
            run._element.insert(0, rpr)

    bullets = [p for p in paras if p.style.name == "List Paragraph"]
    assert len(bullets) == 8, len(bullets)
    for p, text in zip(bullets, SUSTAINABLE):
        for r in list(p.runs):
            r._element.getparent().remove(r._element)
        p.add_run(text)
    for p in bullets[len(SUSTAINABLE):]:
        p._element.getparent().remove(p._element)

    assert len(d.tables) == 2
    for t, person in zip(d.tables, PEOPLE):
        rows = t.rows
        labels = [r.cells[0].text.strip() for r in rows]
        assert labels[0].startswith("Name") and labels[11].startswith("Project Experience"), labels
        set_lines(value_cell(rows[0]), [person["name"]])
        set_lines(rows[1].cells[1], [person["title"]])
        assert rows[1].cells[2].text.strip().startswith("Years of Experience")
        set_lines(rows[1].cells[3], [person["years"]])
        set_lines(value_cell(rows[2]), person["cred"])
        set_lines(value_cell(rows[3]), [person["bio"]])
        set_lines(value_cell(rows[4]), [person["role"]])
        set_lines(value_cell(rows[5]), person["edu"])
        set_lines(value_cell(rows[6]), person["mem"])
        set_lines(value_cell(rows[7]), [person["kp1"]])
        set_lines(value_cell(rows[8]), [person["kp1d"]])
        set_lines(value_cell(rows[9]), [person["kp2"]])
        set_lines(value_cell(rows[10]), [person["kp2d"]])
        set_lines(value_cell(rows[11]), person["list"])

    d.save(OUT)
    print("wrote", OUT)


if __name__ == "__main__":
    sys.exit(main())
