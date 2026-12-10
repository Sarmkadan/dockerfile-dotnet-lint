FROM mcr.microsoft.com/dotnet/sdk:latest
WORKDIR /src
COPY . .
RUN dotnet restore
RUN dotnet publish -c Release -o /app
ENV ASPNETCORE_URLS=http://+:5000
EXPOSE 80
USER root
HEALTHCHECK CMD curl -f http://localhost:5000/health || exit 1
ENTRYPOINT ["dotnet", "/app/Api.dll"]
