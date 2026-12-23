FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
EXPOSE 8080
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY MortgageFlow.MockEncompassService.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish --no-restore
FROM runtime AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
COPY docker-entrypoint.sh /usr/local/bin/mortgageflow-entrypoint
RUN chmod 0755 /usr/local/bin/mortgageflow-entrypoint
USER root
ENTRYPOINT ["/usr/local/bin/mortgageflow-entrypoint"]
