FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY KarakusAluminyum.Web.csproj ./
# Sunucu linux-x64: yalnızca bu platformun yerel kütüphaneleri (SkiaSharp vb.) imaja girer.
RUN dotnet restore ./KarakusAluminyum.Web.csproj -r linux-x64
COPY . ./
RUN dotnet publish ./KarakusAluminyum.Web.csproj -c Release -r linux-x64 --self-contained false -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "KarakusAluminyum.Web.dll"]
