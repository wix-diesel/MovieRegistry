using Microsoft.Extensions.Configuration;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieRegistry.ImageJobs;
using MovieRegistry.ImageProcessing;
using MovieRegistry.ImageConversion.Worker;

if (args.Contains("--initialize", StringComparer.Ordinal))
{
    var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddEnvironmentVariables().Build();
    var options = new ImageJobOptions();
    Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(config.GetSection("ImageJobs"), options);
    var store = new ImageJobStorage(Microsoft.Extensions.Options.Options.Create(options));
    await store.Blobs.GetBlobContainerClient(options.InputContainer).CreateIfNotExistsAsync();
    await store.Blobs.GetBlobContainerClient(options.StatusContainer).CreateIfNotExistsAsync();
    await store.Blobs.GetBlobContainerClient(options.OutputContainer).CreateIfNotExistsAsync(Azure.Storage.Blobs.Models.PublicAccessType.Blob);
    await store.Queue.CreateIfNotExistsAsync();
    return;
}
var builder = FunctionsApplication.CreateBuilder(args);
builder.Services.Configure<ImageJobOptions>(builder.Configuration.GetSection("ImageJobs"));
builder.Services.AddSingleton<ImageJobStorage>();
builder.Services.AddSingleton<ImageUploadProcessor>();
builder.Services.AddSingleton<ImageConversionHandler>();
builder.Build().Run();
