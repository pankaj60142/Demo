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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Demo
{
    public class Startup
    {
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddTransient<IDataContext, DataContext>();
            services.AddTransient<IAccountRepository, AccountRepository>();
            services.AddTransient<IHelper, Helper>();
            services.AddTransient<IAccountService, AccountService>();
            services.AddControllers();
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo { Title = "Demo", Version = "v1" });
            });
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            ConfigureLog4Net(env);

            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
                app.UseSwagger();
                app.UseSwaggerUI(c => c.SwaggerEndpoint("./v1/swagger.json", "Demo v1"));
            }

            app.UseHttpsRedirection();

            app.UseRouting();

            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }

        // Load log4net settings once at startup instead of on every request.
        // Skipped in the "Testing" environment so tests don't try to write logs to SQL Server.
        private static void ConfigureLog4Net(IWebHostEnvironment env)
        {
            if (env.IsEnvironment("Testing"))
            {
                return;
            }

            var configFile = new FileInfo(Path.Combine(env.ContentRootPath, "Log4Net.config"));
            var repository = LogManager.GetRepository(typeof(Startup).Assembly);
            XmlConfigurator.Configure(repository, configFile);
        }
    }
}
