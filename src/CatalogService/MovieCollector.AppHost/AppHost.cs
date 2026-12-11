var builder = DistributedApplication.CreateBuilder(args);

builder.AddProject<Projects.CatalogServce_API>("moviecollector");

builder.AddProject<Projects.MovieRegistry_Import_API>("movieregister-api");

builder.AddProject<Projects.UserManager_API>("usermanager");

builder.Build().Run();
