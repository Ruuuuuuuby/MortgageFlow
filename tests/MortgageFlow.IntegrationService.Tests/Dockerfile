FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /src
COPY . .
RUN dotnet restore MortgageFlow.sln
CMD ["dotnet", "test", "MortgageFlow.sln", "--no-restore"]
