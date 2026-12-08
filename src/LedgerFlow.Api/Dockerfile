FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props LedgerFlow.sln ./
COPY src/Shared/LedgerFlow.Shared.csproj src/Shared/
COPY src/Modules/Identity/LedgerFlow.Modules.Identity.csproj src/Modules/Identity/
COPY src/Modules/Invoices/LedgerFlow.Modules.Invoices.csproj src/Modules/Invoices/
COPY src/Modules/Approvals/LedgerFlow.Modules.Approvals.csproj src/Modules/Approvals/
COPY src/Modules/Payments/LedgerFlow.Modules.Payments.csproj src/Modules/Payments/
COPY src/Modules/Ledger/LedgerFlow.Modules.Ledger.csproj src/Modules/Ledger/
COPY src/Modules/Reconciliation/LedgerFlow.Modules.Reconciliation.csproj src/Modules/Reconciliation/
COPY src/Modules/Audit/LedgerFlow.Modules.Audit.csproj src/Modules/Audit/
COPY src/Modules/Reporting/LedgerFlow.Modules.Reporting.csproj src/Modules/Reporting/
COPY src/Workers/LedgerFlow.Workers.csproj src/Workers/
COPY src/LedgerFlow.Api/LedgerFlow.Api.csproj src/LedgerFlow.Api/

RUN dotnet restore src/LedgerFlow.Api/LedgerFlow.Api.csproj

COPY src/ src/
RUN dotnet publish src/LedgerFlow.Api/LedgerFlow.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "LedgerFlow.Api.dll"]
