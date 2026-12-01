namespace ProbablyTheLatest.Settings
{
    /// <summary>First-run settings: the Arch build share and a sample AGT and Zimra set-up for 27.20.</summary>
    internal static class Defaults
    {
        public static AppSettings Create()
        {
            var settings = new AppSettings();
            settings.Products.Add(new Product
            {
                Name = "Arch",
                BuildShareFolder = @"\\archsvr1\Apps\Arch\Update",
                InstalledProductNames = "ArchG1*",
            });

            foreach (var name in new[] { "AGT", "Zimra" })
            {
                settings.Implementations.Add(new Implementation
                {
                    Name = name,
                    SourceFolder = @"{library}\{version}\" + name,
                    ArchFiles = "TransactionBridge_" + name + "*.dll",
                    ServiceControllerFiles = "TransactionBridge_" + name + "*.dll",
                    BridgeImplementationType = "Fiscal",
                    BridgeImplementationValue = name,
                });
            }

            settings.Environments.Add(new QaEnvironment { Name = "Zimra 27.20", Product = "Arch", Version = "27.20", Implementation = "Zimra" });
            settings.Environments.Add(new QaEnvironment { Name = "AGT 27.20", Product = "Arch", Version = "27.20", Implementation = "AGT" });
            settings.LastEnvironment = "Zimra 27.20";
            return settings;
        }
    }
}
