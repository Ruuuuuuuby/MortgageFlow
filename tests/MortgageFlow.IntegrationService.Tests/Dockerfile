FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /src
COPY . .
RUN dotnet restore tests/MortgageFlow.IntegrationService.Tests/MortgageFlow.IntegrationService.Tests.csproj
CMD ["dotnet", "test", "tests/MortgageFlow.IntegrationService.Tests/MortgageFlow.IntegrationService.Tests.csproj", "--no-restore"]
