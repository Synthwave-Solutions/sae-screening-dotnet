// Fill in, then: az deployment group create -g <rg> -f infra/main.bicep -p infra/main.bicepparam
// Secrets are not here: put them in Key Vault (see infra/modules/keyvault.bicep for the names).
using 'main.bicep'

param prefix = 'saescr'
param env = 'dev'
param budgetAmount = 200                       // [confirm with Kyle]
param budgetContactEmails = []                 // e.g. ['kyle.hickson@...']
param deployPostgres = false

// Claude through Microsoft Foundry, in Solar Africa's tenant
param foundryResource = ''                     // Foundry resource name
param foundryModel = 'claude-sonnet-5-5'

// Monday.com
param mondayBoardId = ''                       // from scripts/setup_monday_board.py
param xcoEscalationUserId = ''                 // Rethabile's Monday user id

// Microsoft Graph and SharePoint
param graphTenantId = ''
param graphClientId = ''                       // app registration with Sites.Selected
param sharepointSiteId = ''                    // the screening site id
param sharepointScreeningsPath = 'Environmental Screenings'
param sharepointLayersPath = ''                // where Gabby keeps the screening layers
param annexureAPath = ''                       // e.g. 'Environmental Screenings/Annexure A.docx'

// Slack, the EXCO channel
param slackExcoChannelId = ''                  // channel id, e.g. C0123456789
param excoApproverSlackIds = ''                // comma separated Slack user ids; empty = anyone in the channel

// SearchWorks, only after sign-off (CK-D17)
param searchworksApiUrl = ''                   // paths and auth: config/searchworks.yaml

// Research tools
param researchBackend = 'tavily'               // tavily | foundry | off (ADR-56)
param sharepointResearchPaths = 'Environmental Screenings'  // plus the knowledge folders, comma separated
