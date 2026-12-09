# Build from the repository root:  docker build -f src/FamilyFinance.Relay/Dockerfile -t familyfinance-relay .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/FamilyFinance.Relay/FamilyFinance.Relay.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FamilyFinance.Relay.dll"]
