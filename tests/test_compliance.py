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


def test_name_match_without_registration_is_a_note_not_a_flag():
    out = run([Entity("client", "Acme Solar", "2020/2/07")], Hits(KycHit("Acme Solar", "sanctions", "SW p.1")))
    assert out["status"] == "clear"
    assert out["findings"][0]["severity"] == "note"


def test_confirmed_kyc_hit_flags():
    out = run([Entity("client", "Acme Solar", "2020/2/07")],
              Hits(KycHit("Acme Solar", "sanctions", "SW p.1", registration="2020/2/07")))
    assert out["status"] == "flag"


def test_parent_is_checked_too():
    out = run([Entity("client", "Clean Co", "1"), Entity("parent", "Big Distillery Group", "2")])
    assert out["status"] == "flag" and out["findings"][0]["entity"] == "Big Distillery Group"
