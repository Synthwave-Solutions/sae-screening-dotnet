# Build notes for the Solar Africa team

Short notes from Pétanque NXT for building the agents in your own repository. The reference in this zip is a
worked example to compare with your skeleton, not a replacement: your repository, Terraform and Cosmos DB choices
stand. Take what is useful.

## What changes with C#, and what does not

- The scope, the agents and the decisions from sessions 2 and 3 stay the same. Only the language and framework change.
- LangGraph becomes Microsoft Agent Framework. Azure, AI Foundry and Container Apps stay as they are.
- The C# choices are recorded in ADR-59 to ADR-66 ([`adr`](adr/README.md)).

## Points to watch

1. **Human waits.** Missing information, the assignment of the environmental rep, the plan approval and the EXCO
   decision take hours or days. In the reference they are Agent Framework request ports, and the workflow is
   checkpointed (files locally, Cosmos DB in Azure), so it resumes after days and after a restart
   (`WorkflowTests`). If you prefer Durable Task for checkpointing, `Microsoft.Agents.AI.DurableTask` is the
   alternative.
2. **Shapefiles.** NetTopologySuite reads them but does not reproject. Buffers in metres need a metric projection,
   which ProjNet handles. With the 7 GB layer set, use a spatial index or a bounding-box filter before the
   intersections, otherwise one screening gets slow.
3. **Personal information.** KYC data stays with the Compliance & KYC agent and in the check document. The
   Coordinator and the other agents only receive clear or flag, with the reasons (requirement R-123).
4. **Structured output.** Every model call returns a typed result (`IChatClient.GetResponseAsync<T>`), validated
   before the workflow continues, so a malformed answer never moves an item on the board.

## Getting started

- `dotnet test Sae.Screening.sln` runs all 185 tests without any external service.
- [`setup.md`](setup.md) lists every setting and secret.
- [`user-stories.md`](user-stories.md) has the jobs to be done, user stories and flowcharts per agent, next to the
  code that implements them.

## Target for Tuesday 17 November

The board and its webhook, a filled-in form that starts the Coordinator, and the plan written.

Prerequisites: the model subscription and region and the Slack app for the EXCO channel (Kyle), and the one-time
authorisation of the Monday app by someone with access to the screening board.
