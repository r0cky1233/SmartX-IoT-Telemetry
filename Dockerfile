# Build context: the solution root (the folder that contains SmartXSystem.sln)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish SmartX.Api/SmartX.Api.csproj -c Release -o /app/api
RUN dotnet publish SmartX.DeviceSimulator/SmartX.DeviceSimulator.csproj -c Release -o /app/sim

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS api
WORKDIR /app
COPY --from=build /app/api .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SmartX.Api.dll"]

FROM mcr.microsoft.com/dotnet/runtime:9.0 AS simulator
WORKDIR /app
COPY --from=build /app/sim .
ENTRYPOINT ["dotnet", "SmartX.DeviceSimulator.dll"]
