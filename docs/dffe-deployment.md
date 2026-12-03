# Deploy the DFFE integration

Choose the deployment unit that matches the application. An application that references the NuGet package ships the DFFE assembly with its own published output. The CLI can run as a scheduled process. The repository’s Dockerfile hosts the full ASP.NET Core screening coordinator, including Monday and Slack webhooks. All three query the government-hosted DFFE service over HTTPS.

## Publish the standalone CLI

From the repository root at tag `dffe-v1.5`, publish a framework-dependent build. Copy the entire output directory to a host with the .NET 10 runtime. Allow outbound HTTPS to `screening.environment.gov.za` and give the process read access to the site file and write access to its output directory.

```bash
dotnet publish tools/Sae.Screening.DffeCli -c Release -o ./out/dffe
dotnet ./out/dffe/dffe.dll version
dotnet ./out/dffe/dffe.dll screen site.wkt --json result.json
```

Run the last two commands on the target host. Expect an integer version followed by a screening result. For scheduled runs, retain the JSON and exit status together. Start with one site and inspect partial results before queuing more. For an existing service using the library, publish the consuming application as usual and run the same polygon through its integration. [Sample site and C# integration](dffe-integration.md)

## Deploy the screening coordinator to Azure Container Apps

Use the released source from the [checkout instructions](dffe-integration.md#run-the-tool). These Bash commands assume an existing Container App, Azure Container Registry (ACR), authenticated Azure CLI and the team’s Terraform-managed infrastructure. Use a staging app for the first run.

1. Complete the [tenant setup](setup.md), including the managed identity, Key Vault secrets, durable checkpoint storage, OAuth callbacks, SharePoint site and layer mount. Set the app’s public HTTPS URL in `Screening__PublicUrl`. The reference implementation uses Cosmos DB for its Azure checkpoint and index stores. Teams using Azure SQL in their own coordinator can use the standalone DFFE library independently.
2. Configure ingress with target port **8080**, allow the app identity to pull the ACR image, and keep one active replica. The coordinator uses an in-process lock. Confirm the role assignments and mount on staging before enabling real webhooks.
3. Set the shell variables `RG`, `APP` and `ACR` to the intended resource group, Container App name and registry name. Verify the selected subscription and build a revision from the tested checkout.

```bash
set -eu
az account show --query '{subscription:name,id:id}' -o table
dotnet test Sae.Screening.sln -c Release
TAG=$(git rev-parse --short=12 HEAD)
REGISTRY=$(az acr show --name "$ACR" --query loginServer -o tsv)
az acr build --registry "$ACR" --image "sae-screening:$TAG" .
az containerapp update --resource-group "$RG" --name "$APP" \
  --image "$REGISTRY/sae-screening:$TAG" --min-replicas 1 --max-replicas 1 \
  --set-env-vars ASPNETCORE_ENVIRONMENT=Production Screening__ConnectorsMode=real Screening__DffeBackendEnabled=true
```

For Azure DevOps, the [pipeline template](../azure-pipelines.yml) runs tests, pushes the image and updates the app. Set the registry, app, resource group and service connections, and point the pipeline at the source revision containing DFFE. Its default trigger follows `main`.

## Verify the rollout

```bash
FQDN=$(az containerapp show -g "$RG" -n "$APP" --query properties.configuration.ingress.fqdn -o tsv)
curl --fail --show-error "https://$FQDN/health"
az containerapp logs show -g "$RG" -n "$APP" --tail 50
```

The health response should include `"status":"ok"`. It checks API availability. To verify the DFFE path, submit a ground-mount test item with a known site polygon on the staging board, complete the approval and compliance steps, and inspect the generated report. Look for the DFFE methodology, data version and per-theme ratings. Compare them against the official tool for the same footprint and methodology. Resolve any partial results before enabling production traffic. The reference implementation’s tenant integrations require testing in the target tenant.

If the backend becomes unavailable, use `Screening__DffeBackendEnabled=false` and supply the DFFE report PDF in the screening’s `03 DFFE` folder. Restore the flag after the live check succeeds. For an application regression, redeploy the previous known-good image and settings through the same pipeline, then repeat the health and screening checks. See [operations](operations.md) and the [Azure Container Apps CLI reference](https://learn.microsoft.com/en-us/cli/azure/containerapp).
