"""The Kanban lanes the agent moves cards through. Same names as config/board.yaml. [confirm with Gabby]"""
NEW = "New request"
MISSING_INFO = "Missing information"
PLAN_APPROVAL = "Plan for approval"
COMPLIANCE = "Compliance"
FLAGGED = "Flagged (EXCO decision)"  # session 3: the flagged lane, Rethabile tagged, EXCO decides in Slack
ESCALATED = FLAGGED  # session 2 name, kept for callers
SCREENING = "Screening"
REPORT = "Report and fact-check"
DONE = "Done"
FINISHED_NOT_COMPLIANT = "Finished (not compliant)"
