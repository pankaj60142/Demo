using Demo.Controllers;
using Demo.Services;
using Demo.Services.Helper;
using Demo.Services.Queries;
using Demo.Services.Repository;
using Demo.Services.Services;
using log4net;
using log4net.Config;
using log4net.Repository;
using log4net.Repository.Hierarchy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;

namespace Demo
{
    public class Startup
    {
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // "SqlServer" (default) or "InMemory". Set with Database:Provider in appsettings.json
        // or the Database__Provider environment variable.
        private bool UseInMemoryDatabase
        {
            get
            {
                var provider = Configuration["Database:Provider"];
                if (string.IsNullOrWhiteSpace(provider) || provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (provider.Equals("InMemory", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                throw new InvalidOperationException(
                    $"Unknown Database:Provider '{provider}'. Use 'SqlServer' or 'InMemory'.");
            }
        }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddTransient<IDataContext, DataContext>();
            if (UseInMemoryDatabase)
            {
                // One shared instance, so changes last for the lifetime of the app.
                services.AddSingleton<IAccountRepository, InMemoryAccountRepository>();
            }
            else
            {
                services.AddTransient<IAccountRepository, AccountRepository>();
            }
            services.AddTransient<IHelper, Helper>();
            services.AddTransient<IAccountService, AccountService>();
            services.AddControllers();
            // Built-in OpenAPI document generation (served at /openapi/v1.json in Development).
            services.AddOpenApi("v1", options =>
            {
                options.AddDocumentTransformer((document, context, cancellationToken) =>
                {
                    document.Info = new OpenApiInfo { Title = "Demo", Version = "v1" };
                    return Task.CompletedTask;
                });
            });
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            ConfigureLog4Net(env, UseInMemoryDatabase);

            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }

            app.UseHttpsRedirection();

            app.UseRouting();

            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();

                if (env.IsDevelopment())
                {
                    endpoints.MapOpenApi();                 // /openapi/v1.json
                    endpoints.MapScalarApiReference(options => options.WithTitle("Demo API")); // /scalar
                }
            });
        }

        // Load log4net settings once at startup instead of on every request.
        // Skipped in the "Testing" environment so tests don't try to write logs to SQL Server.
        private static void ConfigureLog4Net(IWebHostEnvironment env, bool inMemoryDatabase)
        {
            if (env.IsEnvironment("Testing"))
            {
                return;
            }

            var configPath = Path.Combine(env.ContentRootPath, "Log4Net.config");
            var repository = LogManager.GetRepository(typeof(Startup).Assembly);

            if (!inMemoryDatabase)
            {
                XmlConfigurator.Configure(repository, new FileInfo(configPath));
                return;
            }

            // With the in-memory database there is no SQL Server for the Log table. Drop the
            // database appender before log4net loads it (it connects as soon as it is created),
            // and keep only the file appender.
            var config = new XmlDocument();
            config.Load(configPath);
            foreach (var node in config.SelectNodes("/log4net/appender[@name='AdoNetAppender'] | /log4net/root/appender-ref[@ref='AdoNetAppender']")
                                       .Cast<XmlNode>().ToList())
            {
                node.ParentNode.RemoveChild(node);
            }
            XmlConfigurator.Configure(repository, config.DocumentElement);
        }
    }
}
