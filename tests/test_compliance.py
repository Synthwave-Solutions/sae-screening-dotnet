from specialists.compliance.agent import Entity, KycHit, run


class Hits:
    def __init__(self, *hits):
        self.hits = hits

    def check(self, entity):
        return [h for h in self.hits if h.entity_name == entity.name]


def test_sub_category_match_flags_with_list_version():
    out = run([Entity("client", "Highveld Brewery", "2019/1/07", "brewing")])
    assert out["status"] == "flag"
    f = out["findings"][0]
    assert f["kind"] == "exclusion" and "brewery" in f["detail"] and "version" in f["source"]


def test_a_different_registration_number_is_another_company_so_a_note():
    out = run([Entity("client", "Acme Solar", "2020/2/07")],
              Hits(KycHit("Acme Solar", "sanctions", "SW p.1", registration="2019/9/07")))
    assert out["status"] == "clear"
    assert out["findings"][0]["severity"] == "note"


def test_a_sanctions_hit_without_a_registration_number_fails_closed():  # review finding 7, ADR-64
    out = run([Entity("client", "Acme Solar", "2020/2/07")], Hits(KycHit("Acme Solar", "sanctions", "SW p.1")))
    assert out["status"] == "flag" and "to confirm" in out["findings"][0]["detail"]
    legal = run([Entity("client", "Acme Solar", "2020/2/07")], Hits(KycHit("Acme Solar", "legal", "SW p.2")))
    assert legal["findings"][0]["severity"] == "note"


def test_confirmed_kyc_hit_flags():
    out = run([Entity("client", "Acme Solar", "2020/2/07")],
              Hits(KycHit("Acme Solar", "sanctions", "SW p.1", registration="2020/2/07")))
    assert out["status"] == "flag"


def test_parent_is_checked_too():
    out = run([Entity("client", "Clean Co", "1"), Entity("parent", "Big Distillery Group", "2")])
    assert out["status"] == "flag" and out["findings"][0]["entity"] == "Big Distillery Group"


# ---- session 3 -------------------------------------------------------------------------------------------
import io

from specialists.compliance import agent, annexure, document
from specialists.compliance.privacy import redact
from specialists.compliance.research import OnlineResearch
from specialists.compliance.searchworks import read_report


def _docx(paragraphs):
    from docx import Document

    d = Document()
    for p in paragraphs:
        d.add_paragraph(p)
    buf = io.BytesIO()
    d.save(buf)
    return buf.getvalue()


def test_annexure_a_from_word_is_split_into_versioned_criteria():
    a = annexure.load(_docx(["Annexure A: Exclusion list", "1. Production of alcoholic beverages",
                             "2. Projects that clear primary or indigenous forest", "3. Coal mining"]), "Annexure A.docx")
    assert [c.text for c in a.criteria][1].startswith("Projects that clear")
    assert len(a.criteria) == 3 and a.version.startswith("Annexure A.docx sha256:")
    assert annexure.load(_docx(["1. Coal mining"]), "Annexure A.docx").version != a.version


def test_annexure_a_yaml_keywords_flag_deterministically():
    a = annexure.load(b"name: Annexure A\nversion: '3'\ncriteria:\n  - {id: A7, text: Coal, keywords: [coal]}\n",
                      "a.yaml")
    out = agent.run([agent.Entity("client", "Karoo Coal Holdings")], rules=agent.load_rules(), annexure=a)
    assert out["status"] == "flag" and out["findings"][0]["criterion_id"] == "A7"
    assert out["list_versions"] == {"Annexure A": "3"}


def test_contract_type_decides_whether_litigation_is_a_flag():
    hits = Hits(KycHit("Acme Solar", "legal", "SW p.4", registration="2020/2/07", summary="three open lawsuits"))
    e = [Entity("client", "Acme Solar", "2020/2/07")]
    ppa = run(e, hits, project=agent.Project(contract_type="PPA"))
    orp = run(e, hits, project=agent.Project(contract_type="Outright purchase"))
    assert ppa["status"] == "flag" and orp["status"] == "clear"
    assert "note under contract type outright purchase" in orp["findings"][0]["detail"]


def test_sanctions_flag_under_any_contract_type():
    hits = Hits(KycHit("Acme Solar", "sanctions", "SW p.1", registration="2020/2/07"))
    assert run([Entity("client", "Acme Solar", "2020/2/07")], hits,
               project=agent.Project(contract_type="Outright purchase"))["status"] == "flag"


def test_online_research_keeps_sources_and_low_confidence_is_a_note():
    rules = agent.load_rules()

    def fake_research(prompt, n):
        assert "Acme Solar" in prompt and n == 8
        return (('Findings below.\n{"findings": ['
                '{"category": "legal", "summary": "Fined by regulator", "source_url": "https://news.example/a", '
                '"source_date": "2026-05-01", "confidence": "high"},'
                '{"category": "sanctions", "summary": "Similar name listed", "source_url": "https://list.example/b", '
                '"source_date": "2026-01-01", "confidence": "low"},'
                '{"category": "legal", "summary": "No source"}]}'),
                [{"url": "https://news.example/a"}, {"url": "https://list.example/b"}])

    out = run([Entity("client", "Acme Solar", "2020/2/07")], rules=rules, research=OnlineResearch(fake_research, rules),
              project=agent.Project(contract_type="PPA"))
    sev = {f["source"]: f["severity"] for f in out["findings"]}
    # session 3: SearchWorks is the KYC check; online research only adds notes
    assert sev == {"https://news.example/a": "note", "https://list.example/b": "note"}
    assert out["status"] == "clear" and "supplementary to SearchWorks" in out["findings"][0]["detail"]


def test_unread_searchworks_report_is_never_silently_clear():
    from pypdf import PdfWriter

    w = PdfWriter()
    w.add_blank_page(200, 200)
    buf = io.BytesIO()
    w.write(buf)
    # a blank page has no terms: nothing found
    assert read_report(buf.getvalue(), "SearchWorks.pdf", [Entity("client", "A", "1")]) == []
    text_report = b"Company A. Litigation: two pending lawsuits."
    hits = read_report(text_report, "SearchWorks.txt", [Entity("client", "A", "1")])
    assert hits and hits[0].category == "legal" and hits[0].registration == "1"
    assert run([Entity("client", "A", "1")], Hits(*hits), project=agent.Project(contract_type="PPA"))["status"] == "flag"


def test_privacy_redacts_sa_id_numbers_emails_and_phones_but_not_registrations():
    text = "ID 8001015009087, reg 2020/000001/07, mail jan@x.co.za, call 082 123 4567"
    out = redact(text)
    assert "8001015009087" not in out and "[ID number]" in out
    assert "2020/000001/07" in out and "[email]" in out and "[phone]" in out


def test_what_leaves_the_agent_has_no_kyc_details():
    hits = Hits(KycHit("Acme Solar", "sanctions", "SW p.1", registration="2020/2/07", summary="listed by OFAC"))
    out = run([Entity("client", "Acme Solar", "2020/2/07")], hits)
    pub = agent.public_summary(out)
    assert "findings" not in pub and pub["flags"] == 1 and pub["flag_kinds"] == ["kyc"]


def test_check_document_and_decision():
    from docx import Document

    out = run([Entity("client", "Highveld Brewery", "1")])
    fields = {"company_name": "Highveld Brewery", "contract_type": "PPA", "project_description": "rooftop PV"}
    doc = document.build(out, fields)
    text = "\n".join(p.text for p in Document(io.BytesIO(doc)).paragraphs)
    assert "1. Verdict" in text and "FLAG" in text and "Waiting for EXCO" in text
    doc2 = document.add_decision(doc, {"decision": "exception", "by": "EXCO member", "at": "2026-11-10",
                                       "grounds": "funder accepts it"})
    tables = Document(io.BytesIO(doc2)).tables
    assert tables[-1].rows[1].cells[3].text == "funder accepts it"
    msg = document.exco_message(fields | {"company_name": "ID 8001015009087"}, agent.public_summary(out), "https://x")
    assert "PPA" in msg and "rooftop PV" in msg and "8001015009087" not in msg


def test_monitoring_is_opt_in_and_stops_when_the_proposal_is_lost():
    rules = agent.load_rules()
    assert not agent.monitoring_wanted({}, rules).enabled
    assert agent.monitoring_wanted({"monitor_client": "yes", "proposal_status": "open"}, rules).enabled
    assert not agent.monitoring_wanted({"monitor_client": "yes", "proposal_status": "lost"}, rules).enabled
