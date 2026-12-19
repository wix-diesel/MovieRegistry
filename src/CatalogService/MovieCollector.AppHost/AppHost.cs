var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("moviecollector", "../CatalogServce.API/CatalogServce.API.csproj");
builder.AddDotnetProject("movieregister-api", "../../ImportService/MovieRegistry.Import.API/MovieRegistry.Import.API.csproj");
builder.AddDotnetProject("usermanager", "../../UserManager/UserManager.API/UserManager.API.csproj");

builder.Build().Run();
