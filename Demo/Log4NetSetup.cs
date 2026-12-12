using log4net;
using log4net.Config;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using System.IO;
using System.Linq;
using System.Xml;

namespace Demo
{
    public static class Log4NetSetup
    {
        // Load log4net settings once at startup instead of on every request.
        // Skipped in the "Testing" environment so tests don't try to write logs to SQL Server.
        public static void Configure(IWebHostEnvironment env, bool inMemoryDatabase)
        {
            if (env.IsEnvironment("Testing"))
            {
                return;
            }

            var configPath = Path.Combine(env.ContentRootPath, "Log4Net.config");
            var repository = LogManager.GetRepository(typeof(Log4NetSetup).Assembly);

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
