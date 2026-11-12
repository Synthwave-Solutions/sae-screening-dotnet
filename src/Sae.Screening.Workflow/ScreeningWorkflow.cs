using Microsoft.Agents.AI.Workflows;
using Sae.Screening.Workflow.Steps;

namespace Sae.Screening.Workflow;

/// <summary>
/// The Coordinator as a Microsoft Agent Framework workflow (replaces the LangGraph graph of the Python reference).
///
///   begin -> intake_check --missing--> request_info -> [missing_info] -> info_received -> intake_check
///                  |complete
///                  v
///   assign --unassigned--> await_assignment -> [assignment] -> assignment_received -> assign
///      |assigned (the environmental rep is on the item, set in the daily huddle)
///      v
///   provision -> plan -> request_approval -> [plan_approval] -> plan_decision --changes--> plan
///                                                                               |approved
///                                                                               v
///   compliance_first --flag--> xco_wait -> [xco_decision] -> record_decision --not_compliant--> close_not_compliant
///          |clear                                                  |exception
///          v                                                       v
///   delegate (spatial, DFFE) <-------------------------------------+
///      -> compose (fact-check, report) -> deliver
///
/// [x] is a request port: the run pauses, is checkpointed, and resumes when a person answers, days later if needed.
/// </summary>
public static class ScreeningWorkflow
{
    public static Microsoft.Agents.AI.Workflows.Workflow Build(Deps d)
    {
        var begin = new Begin(d);
        var intake = new Intake(d);
        var requestInfo = new RequestInfo(d);
        var missingPort = Waits.Port(Waits.MissingInfo);
        var infoReceived = new InfoReceived(d);
        var assign = new Assign(d);
        var awaitAssignment = new AwaitAssignment(d);
        var assignmentPort = Waits.Port(Waits.Assignment);
        var assignmentReceived = new AssignmentReceived(d);
        var provision = new Provision(d);
        var plan = new Plan(d);
        var requestApproval = new RequestApproval(d);
        var planPort = Waits.Port(Waits.PlanApproval);
        var planDecision = new PlanDecision(d);
        var compliance = new ComplianceFirst(d);
        var askExco = new AskExco(d);
        var xcoPort = Waits.Port(Waits.XcoDecision);
        var record = new RecordDecision(d);
        var close = new CloseNotCompliant(d);
        var delegateStep = new Steps.Delegate(d);
        var compose = new Compose(d);
        var deliver = new Deliver(d);

        static Func<Step?, bool> Is(string route) => s => s?.Route == route;

        return new WorkflowBuilder(begin)
            .WithName("screening-coordinator")
            .AddEdge(begin, intake)
            .AddEdge(intake, requestInfo, Is("missing"))
            .AddEdge(intake, assign, Is("complete"))
            .AddEdge(requestInfo, missingPort)
            .AddEdge(missingPort, infoReceived)
            .AddEdge(infoReceived, intake)
            .AddEdge(assign, provision, Is("assigned_ok"))
            .AddEdge(assign, awaitAssignment, Is("unassigned"))
            .AddEdge(awaitAssignment, assignmentPort)
            .AddEdge(assignmentPort, assignmentReceived)
            .AddEdge(assignmentReceived, assign)
            .AddEdge(provision, plan)
            .AddEdge(plan, requestApproval)
            .AddEdge(requestApproval, planPort)
            .AddEdge(planPort, planDecision)
            .AddEdge(planDecision, compliance, Is("approved"))
            .AddEdge(planDecision, plan, Is("changes"))
            .AddEdge(compliance, delegateStep, Is("clear"))
            .AddEdge(compliance, askExco, Is("flag"))
            .AddEdge(askExco, xcoPort)
            .AddEdge(xcoPort, record)
            .AddEdge(record, delegateStep, Is("exception"))
            .AddEdge(record, close, Is("not_compliant"))
            .AddEdge(delegateStep, compose)
            .AddEdge(compose, deliver)
            .WithOutputFrom(deliver, close)
            .Build();
    }
}
