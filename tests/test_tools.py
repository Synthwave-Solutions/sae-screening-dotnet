"""Research tools: Tavily, SharePoint search and read, SearchWorks, and the tool-use loop."""
import io
import json
from types import SimpleNamespace as NS

import pytest

from coordinator.clients.connectors import FakeConnectors
from coordinator.tools import Tool, research_tools


def test_tavily_search_redacts_the_query_and_maps_results(monkeypatch):
    from connectors import tavily

    sent = {}

    def fake_post(url, json=None, timeout=None, headers=None):
        sent.update(url=url, body=json, headers=headers)
        return NS(raise_for_status=lambda: None, json=lambda: {"results": [
            {"title": "T", "url": "https://n.example/a", "content": "c", "published_date": "2026-05-01", "score": 0.9}]})

    monkeypatch.setenv("TAVILY_API_KEY", "tvly-test")
    monkeypatch.setattr(tavily.httpx, "post", fake_post)
    out = tavily.search("Acme Solar director 8001015009087 lawsuit", max_results=50, topic="news")
    assert sent["url"].endswith("/search") and sent["headers"]["Authorization"] == "Bearer tvly-test"
    assert "8001015009087" not in sent["body"]["query"] and sent["body"]["max_results"] == 20
    assert "country" not in sent["body"]  # country only applies to the general topic
    assert out == [{"title": "T", "url": "https://n.example/a", "content": "c", "published_date": "2026-05-01", "score": 0.9}]


def test_text_from_word_pdf_and_text():
    from docx import Document
    from pypdf import PdfWriter

    from connectors.textract import to_text

    d = Document()
    d.add_paragraph("Exclusion: alcohol above 10% of revenue")
    t = d.add_table(rows=1, cols=2)
    t.rows[0].cells[0].text, t.rows[0].cells[1].text = "Coal", "excluded"
    buf = io.BytesIO()
    d.save(buf)
    text = to_text(buf.getvalue(), "IFC list.docx")
    assert "alcohol above 10%" in text and "Coal | excluded" in text
    w = PdfWriter()
    w.add_blank_page(100, 100)
    pdf = io.BytesIO()
    w.write(pdf)
    assert to_text(pdf.getvalue(), "a.pdf").startswith("[page 1]")
    assert "cannot be read" in to_text(b"x", "a.xlsx")
    assert to_text(b"x" * 100, "a.txt", limit=10).endswith("truncated at 10 characters]")


def test_sharepoint_reading_is_limited_to_the_research_folders(monkeypatch):
    from connectors import sharepoint

    monkeypatch.setenv("SHAREPOINT_RESEARCH_PATHS", "Environmental Screenings, Knowledge/Exclusions")
    assert sharepoint._allowed("Environmental Screenings/Farm 1/04 Compliance/x.docx")
    assert sharepoint._allowed("Knowledge/Exclusions/IFC list.pdf")
    assert not sharepoint._allowed("HR/salaries.xlsx")
    with pytest.raises(PermissionError):
        sharepoint.read_text("HR/salaries.xlsx")


def test_searchworks_calls_the_configured_search(monkeypatch):
    from connectors import kyc

    calls = {}

    def fake_request(method, url, timeout=None, headers=None, params=None, json=None):
        calls.update(method=method, url=url, headers=headers, params=params, json=json)
        return NS(status_code=200, raise_for_status=lambda: None, headers={"content-type": "application/json"},
                  json=lambda: {"hits": [{"list": "OFAC"}]}, content=b"")

    assert kyc.call("company_report", "Acme") is None  # not configured: nothing is called
    monkeypatch.setenv("SEARCHWORKS_API_URL", "https://sw.example/api")
    monkeypatch.setenv("SEARCHWORKS_API_KEY", "k")
    monkeypatch.setattr(kyc.httpx, "request", fake_request)
    name, content = kyc.call("compliance_screening", "Acme Solar", "2020/2/07")
    assert calls["url"] == "https://sw.example/api/compliance/screening"
    assert calls["json"] == {"entityName": "Acme Solar", "registrationNumber": "2020/2/07", "entityType": "company"}
    assert calls["headers"]["x-api-key"] == "k"
    assert name.endswith(".json") and json.loads(content) == {"hits": [{"list": "OFAC"}]}


def test_tools_return_errors_to_the_model_and_cap_output():
    t = Tool("boom", "", {}, lambda: 1 / 0)
    assert t.call({}).startswith("error: ZeroDivisionError")
    big = Tool("big", "", {}, lambda: "x" * 50_000)
    assert big.call({}).endswith("[... truncated]")


def test_research_tools_over_the_fake_connectors():
    fake = FakeConnectors(items={})
    fake.web["acme"] = [{"title": "Acme fined", "url": "https://n.example/a", "content": "fined"}]
    fake.files["Knowledge/IFC exclusion list.txt"] = b"Alcohol: excluded above 10% of revenue"
    tools = {t.name: t for t in research_tools(fake, searchworks=True)}
    assert json.loads(tools["web_search"].call({"query": "Acme Solar news"}))[0]["url"] == "https://n.example/a"
    found = json.loads(tools["sharepoint_search"].call({"query": "alcohol"}))
    assert found[0]["path"] == "Knowledge/IFC exclusion list.txt"
    assert "10% of revenue" in tools["sharepoint_read"].call({"path": found[0]["path"]})
    assert "no SearchWorks result" in tools["searchworks_company_lookup"].call({"name": "Acme"})


def _block(**kw):
    return NS(**kw)


def test_tool_loop_with_claude(monkeypatch):
    from coordinator import llm

    replies = [
        NS(stop_reason="tool_use", content=[_block(type="tool_use", id="t1", name="web_search",
                                                   input={"query": "Acme"})]),
        NS(stop_reason="end_turn", content=[_block(type="text", text='{"findings": []}')]),
    ]
    sent = []

    class Messages:
        def create(self, **kw):
            sent.append(kw)
            return replies[len(sent) - 1]

    monkeypatch.setattr(llm, "get_client", lambda: NS(messages=Messages()))
    fake = FakeConnectors(items={})
    fake.web["acme"] = [{"title": "x", "url": "https://n.example/a", "content": "c"}]
    text, log = llm.run_tools("sys", "find", research_tools(fake, sharepoint=False))
    assert text == '{"findings": []}' and log[0]["tool"] == "web_search"
    assert sent[1]["messages"][-1]["content"][0]["type"] == "tool_result"
    assert {t["name"] for t in sent[0]["tools"]} == {"web_search", "web_extract"}


def test_tool_loop_with_azure_openai(monkeypatch):
    from coordinator import llm
    from coordinator.config import get_settings

    monkeypatch.setattr(get_settings(), "llm_provider", "azure_openai")
    call = NS(id="c1", function=NS(name="web_search", arguments='{"query": "Acme"}'))
    replies = [NS(choices=[NS(message=NS(content=None, tool_calls=[call]))]),
               NS(choices=[NS(message=NS(content="done", tool_calls=None))])]
    sent = []

    class Completions:
        def create(self, **kw):
            sent.append(kw)
            return replies[len(sent) - 1]

    monkeypatch.setattr(llm, "_openai", lambda: NS(chat=NS(completions=Completions())))
    text, log = llm.run_tools("sys", "find", research_tools(FakeConnectors(items={}), sharepoint=False))
    assert text == "done" and log[0]["input"] == {"query": "Acme"}
    assert sent[1]["messages"][-1]["role"] == "tool" and sent[0]["tools"][0]["type"] == "function"


def test_compliance_uses_the_tools_and_web_findings_stay_notes(monkeypatch):
    from coordinator import llm
    from coordinator.config import get_settings
    from specialists.compliance import service

    monkeypatch.setattr(llm, "is_configured", lambda: True)
    monkeypatch.setattr(llm, "complete", lambda system, user, max_tokens=16000: "reasons")

    monkeypatch.setattr(llm, "parse", lambda system, user, output, max_tokens=16000: output(hits=[]))
    prompts = []

    def fake_run_tools(system, user, tools, max_turns=12, max_tokens=16000):
        prompts.append(user)
        names = {t.name for t in tools}
        assert {"web_search", "sharepoint_search", "sharepoint_read", "searchworks_company_lookup"} <= names
        if "exclusion check" in user:
            return "Packhouse operator; no alcohol.", [{"tool": "web_search", "input": {}, "output": "[]"}]
        return (('{"findings": [{"category": "legal", "summary": "fined", "source_url": "https://n.example/a", '
                '"source_date": "2026", "confidence": "high"}]}'),
                [{"tool": "web_search", "input": {}, "output": json.dumps([{"url": "https://n.example/a"}])}])

    monkeypatch.setattr(llm, "run_tools", fake_run_tools)
    fake = FakeConnectors(items={})
    fields = {"company_name": "Acme Solar", "company_registration": "2020/2/07", "contract_type": "PPA",
              "site_name": "F", "site_id": "1", "project_description": "packhouse PV"}
    result, _url = service.run_check(fake, get_settings(), fields, "Environmental Screenings/F 1")
    assert result["status"] == "clear"
    web = [f for f in result["findings"] if f["source"].startswith("https://")]
    assert web and all(f["severity"] == "note" for f in web)
    assert len(prompts) == 2  # exclusion clarification, then supplementary KYC research

    prompts.clear()
    service.run_check(fake, get_settings(), fields | {"private_individual": "yes"}, "Environmental Screenings/F 1")
    assert prompts == []  # POPIA: no online research on a private individual
