using log4net;
using log4net.Config;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.IO;
using System.Linq;
using System.Xml;

namespace Demo
{
    public static class Log4NetSetup
    {
        public const string TestingEnvironment = "Testing";

        private const string DatabaseAppender = "AdoNetAppender";

        // Load log4net settings once at startup instead of on every request.
        // Skipped in the "Testing" environment so tests don't try to write logs to SQL Server.
        public static void Configure(IWebHostEnvironment env, IConfiguration configuration, bool inMemoryDatabase)
        {
            if (env.IsEnvironment(TestingEnvironment))
            {
                return;
            }

            var config = new XmlDocument();
            config.Load(Path.Combine(env.ContentRootPath, "Log4Net.config"));

            if (inMemoryDatabase)
            {
                // With the in-memory database there is no SQL Server for the Log table. Drop the
                // database appender before log4net loads it (it connects as soon as it is created),
                // and keep only the file appender.
                foreach (var node in config.SelectNodes($"/log4net/appender[@name='{DatabaseAppender}'] | /log4net/root/appender-ref[@ref='{DatabaseAppender}']")
                                           .Cast<XmlNode>().ToList())
                {
                    node.ParentNode.RemoveChild(node);
                }
            }
            else
            {
                UseAppConnectionString(config, configuration.GetConnectionString("log4net"));
            }

            XmlConfigurator.Configure(LogManager.GetRepository(typeof(Log4NetSetup).Assembly), config.DocumentElement);
        }

        // Log4Net.config tells the database appender to read appsettings.json itself, which
        // ignores environment variables and other configuration sources. Give it the app's
        // ConnectionStrings:log4net value instead, so it follows the same settings as the API.
        private static void UseAppConnectionString(XmlDocument config, string connectionString)
        {
            var appender = (XmlElement)config.SelectSingleNode($"/log4net/appender[@name='{DatabaseAppender}']");
            if (appender is null || string.IsNullOrWhiteSpace(connectionString))
            {
                return;
            }

            foreach (var node in appender.SelectNodes("connectionStringName | connectionStringFile | connectionString").Cast<XmlNode>().ToList())
            {
                appender.RemoveChild(node);
            }

            var element = config.CreateElement("connectionString");
            element.SetAttribute("value", connectionString);
            appender.PrependChild(element);
        }
    }
}
