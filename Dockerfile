# Build Stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy csproj files and restore dependencies
COPY ["src/BakkahHolding.Web/BakkahHolding.Web.csproj", "src/BakkahHolding.Web/"]
COPY ["src/BakkahHolding.Application/BakkahHolding.Application.csproj", "src/BakkahHolding.Application/"]
COPY ["src/BakkahHolding.Domain/BakkahHolding.Domain.csproj", "src/BakkahHolding.Domain/"]
COPY ["src/BakkahHolding.Infrastructure/BakkahHolding.Infrastructure.csproj", "src/BakkahHolding.Infrastructure/"]

RUN dotnet restore "src/BakkahHolding.Web/BakkahHolding.Web.csproj"

# Copy everything else and build
COPY . .
WORKDIR "/src/src/BakkahHolding.Web"
RUN dotnet build "BakkahHolding.Web.csproj" -c Release -o /app/build

# Publish Stage
FROM build AS publish
RUN dotnet publish "BakkahHolding.Web.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime Stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

# Copy published files from publish stage
COPY --from=publish /app/publish .

# Set environment variables
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# Run database migrations on startup (optional - comment out if not needed)
# RUN dotnet ef database update

ENTRYPOINT ["dotnet", "BakkahHolding.Web.dll"]
