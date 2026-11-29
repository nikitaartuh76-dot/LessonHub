
# Этот этап используется для сборки проекта службы
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["./src/ASP_FINAL_PROJECT.csproj", "ASP_FINAL_PROJECT/"]
RUN dotnet restore "./ASP_FINAL_PROJECT/ASP_FINAL_PROJECT.csproj"
COPY ./src ./ASP_FINAL_PROJECT
WORKDIR "/src/ASP_FINAL_PROJECT"
RUN dotnet publish "./ASP_FINAL_PROJECT.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore


FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final 
EXPOSE 8080
EXPOSE 8081
USER $APP_UID
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "ASP_FINAL_PROJECT.dll"]