# Build stage: compile and publish the .NET 8 application.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/SmiSorter/SmiSorter.csproj src/SmiSorter/
RUN dotnet restore src/SmiSorter/SmiSorter.csproj

COPY src/SmiSorter/ src/SmiSorter/
RUN dotnet publish src/SmiSorter/SmiSorter.csproj \
    --configuration Release \
    --output /app/publish \
    --no-restore

# Runtime stage: only the .NET runtime and published application.
FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app

COPY --from=build /app/publish ./

# Use the non-root account included in the official .NET runtime image.
USER $APP_UID

ENTRYPOINT ["dotnet", "SmiSorter.dll"]
