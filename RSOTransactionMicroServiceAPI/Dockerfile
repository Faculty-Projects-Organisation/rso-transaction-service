#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=80
EXPOSE 80
EXPOSE 443

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["global.json", "Directory.Packages.props", "Directory.Build.props", "./"]
COPY ["RSOTransactionMicroServiceAPI/RSOTransactionMicroServiceAPI.csproj", "RSOTransactionMicroServiceAPI/packages.lock.json", "RSOTransactionMicroServiceAPI/"]
RUN dotnet restore "./RSOTransactionMicroServiceAPI/RSOTransactionMicroServiceAPI.csproj" --locked-mode
COPY . .
WORKDIR "/src/RSOTransactionMicroServiceAPI"
RUN dotnet build "./RSOTransactionMicroServiceAPI.csproj" -c $BUILD_CONFIGURATION --no-restore -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./RSOTransactionMicroServiceAPI.csproj" -c $BUILD_CONFIGURATION --no-restore -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_ENVIRONMENT Release
ENTRYPOINT ["dotnet", "RSOTransactionMicroServiceAPI.dll"]
