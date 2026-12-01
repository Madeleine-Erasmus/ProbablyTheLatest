namespace ProbablyTheLatest.Settings
{
    /// <summary>First-run settings: the Arch build share and sample Zimra and AGT 27.20 environments.</summary>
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

            // Implementations come from Implementations.xml (see ImplementationStore).
            settings.Environments.Add(new QaEnvironment { Name = "Zimra 27.20", Product = "Arch", Version = "27.20", Implementation = "Zimra" });
            settings.Environments.Add(new QaEnvironment { Name = "AGT 27.20", Product = "Arch", Version = "27.20", Implementation = "AGT" });
            settings.LastEnvironment = "Zimra 27.20";
            return settings;
        }
    }
}
