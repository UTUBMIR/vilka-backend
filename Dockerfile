FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so NuGet layers are cached between builds.
COPY Vilka.csproj ./
RUN dotnet restore Vilka.csproj

COPY . .
RUN dotnet publish Vilka.csproj \
    -c Release \
    -o /app/publish \
    -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# ASPNETCORE_FORWARDEDHEADERS_ENABLED makes ASP.NET Core trust X-Forwarded-* from the
# Vercel proxy, so UseHttpsRedirection() and the auth cookies see the original scheme/host.
ENV ASPNETCORE_URLS=http://+:80 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 80

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Vilka.dll"]
