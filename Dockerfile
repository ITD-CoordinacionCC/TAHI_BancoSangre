FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY TAHI_BancoSangre/TAHI_BancoSangre.csproj TAHI_BancoSangre/
COPY TAHI_BancoSangre.Aplicacion/TAHI_BancoSangre.Aplicacion.csproj TAHI_BancoSangre.Aplicacion/
COPY TAHI_BancoSangre.Dominio/TAHI_BancoSangre.Dominio.csproj TAHI_BancoSangre.Dominio/
COPY TAHI_BancoSangre.Infraestructura/TAHI_BancoSangre.Infraestructura.csproj TAHI_BancoSangre.Infraestructura/
RUN dotnet restore TAHI_BancoSangre/TAHI_BancoSangre.csproj

COPY TAHI_BancoSangre/ TAHI_BancoSangre/
COPY TAHI_BancoSangre.Aplicacion/ TAHI_BancoSangre.Aplicacion/
COPY TAHI_BancoSangre.Dominio/ TAHI_BancoSangre.Dominio/
COPY TAHI_BancoSangre.Infraestructura/ TAHI_BancoSangre.Infraestructura/
COPY docs/banco-sangre.openapi.yml docs/
RUN dotnet publish TAHI_BancoSangre/TAHI_BancoSangre.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=5080
EXPOSE 5080
COPY --from=build /app/publish/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TAHI_BancoSangre.dll"]
