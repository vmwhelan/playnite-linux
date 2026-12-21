using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite
{
    public class ThirdPartyTool
    {
        public LibraryClient Client { get; set; }

        public string Name { get; set; }

        /// <summary>Path to the client icon file; the UI loads it.</summary>
        public string IconPath { get; set; }

        public void Start()
        {
            Client.Open();
        }
    }

    public class ThirdPartyToolsList
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static List<ThirdPartyTool> GetTools(IEnumerable<LibraryPlugin> plugins)
        {
            var tools = new List<ThirdPartyTool>();
            if (plugins?.Any() == true)
            {
                foreach (var plugin in plugins.OrderBy(a => a.Name))
                {
                    try
                    {
                        if (plugin.Client != null && plugin.Client.IsInstalled)
                        {
                            var tool = new ThirdPartyTool()
                            {
                                Client = plugin.Client,
                                Name = plugin.Name
                            };

                            if (plugin.Client?.Icon != null && File.Exists(plugin.Client.Icon))
                            {
                                tool.IconPath = plugin.Client.Icon;
                            }

                            tools.Add(tool);
                        }
                    }
                    catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                    {
                        logger.Error(e, $"Failed to get client info from {plugin.Name}.");
                    }
                }
            }

            return tools;
        }
    }
}
