using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using ProbablyTheLatest.Services;

namespace ProbablyTheLatest.Settings
{
    /// <summary>Base for property grid drop-downs that list names from the current settings.</summary>
    public abstract class NameListConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) => false;

        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) =>
            new StandardValuesCollection(Names(context).ToList());

        protected abstract IEnumerable<string> Names(ITypeDescriptorContext context);

        protected static AppSettings Settings => SettingsStore.Current ?? new AppSettings();
    }

    public sealed class ProductNameConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context) => Settings.Products.Select(p => p.Name);
    }

    public sealed class ImplementationNameConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context) =>
            new[] { "" }.Concat(Settings.Implementations.Select(i => i.Name));
    }

    public sealed class DbNameConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context) => Settings.DbProfiles.Select(d => d.Name);
    }

    /// <summary>Versions found on the product's build share (from the last scan).</summary>
    public sealed class VersionNameConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context)
        {
            var product = context?.Instance is QaEnvironment env ? Settings.FindProduct(env.Product) : null;
            return product == null ? Enumerable.Empty<string>() : BuildCatalog.Cached(product).Select(b => b.Version).Distinct().Reverse();
        }
    }

    /// <summary>Builds of the environment's version, newest first, with empty meaning the latest.</summary>
    public sealed class BuildNameConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context)
        {
            if (!(context?.Instance is QaEnvironment env))
                return Enumerable.Empty<string>();
            var product = Settings.FindProduct(env.Product);
            var builds = product == null ? Enumerable.Empty<string>()
                : BuildCatalog.Cached(product).Where(b => b.Version == env.Version?.Trim()).Select(b => b.Build).Reverse();
            return new[] { "" }.Concat(builds);
        }
    }

    public sealed class ImplementationTypeConverter : NameListConverter
    {
        protected override IEnumerable<string> Names(ITypeDescriptorContext context) => BridgeConfigService.ImplementationTypes;
    }

    /// <summary>Shows an enum's [Description] in the property grid.</summary>
    public sealed class EnumDescriptionConverter : EnumConverter
    {
        public EnumDescriptionConverter(Type type) : base(type) { }

        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            if (destinationType == typeof(string) && value != null && value.GetType().IsEnum)
                return Describe(value);
            return base.ConvertTo(context, culture, value, destinationType);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (value is string text)
                foreach (var item in Enum.GetValues(EnumType))
                    if (Describe(item) == text)
                        return item;
            return base.ConvertFrom(context, culture, value);
        }

        private string Describe(object value)
        {
            var field = EnumType.GetField(value.ToString());
            var attribute = field == null ? null : (DescriptionAttribute)Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute));
            return attribute?.Description ?? value.ToString();
        }
    }
}
