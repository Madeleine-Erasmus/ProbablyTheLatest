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
                Apps = Product.DefaultApps(),
            });

            // Implementations come from Implementations.xml (see ImplementationStore).
            var zimra = new QaEnvironment { Name = "Zimra 27.20", Product = "Arch", Version = "27.20" };
            zimra.Set("Fiscal", "Zimra");
            var agt = new QaEnvironment { Name = "AGT 27.20", Product = "Arch", Version = "27.20" };
            agt.Set("Fiscal", "AGT");
            settings.Environments.Add(zimra);
            settings.Environments.Add(agt);
            settings.LastEnvironment = "Zimra 27.20";
            return settings;
        }
    }
}
