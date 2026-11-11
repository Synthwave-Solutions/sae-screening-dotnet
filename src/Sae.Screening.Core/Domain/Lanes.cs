namespace Sae.Screening.Core.Domain;

/// <summary>The Kanban lanes, same names as resources/board/board.yaml. [confirm with Gabby]</summary>
public static class Lanes
{
    public const string New = "New request";
    public const string MissingInformation = "Missing information";
    public const string PlanForApproval = "Plan for approval";
    public const string Compliance = "Compliance";
    public const string Flagged = "Flagged (EXCO decision)";
    public const string Screening = "Screening";
    public const string Report = "Report and fact-check";
    public const string Done = "Done";
    public const string FinishedNotCompliant = "Finished (not compliant)";
}
