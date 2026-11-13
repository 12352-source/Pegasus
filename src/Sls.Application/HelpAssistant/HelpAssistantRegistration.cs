using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sls.Application.HelpAssistant;

public static class HelpAssistantRegistration
{
    /// <summary>Registers the help assistant from the <c>HelpAssistant</c> settings (docs/11). Needs <see cref="Help.HelpLibrary"/> registered.</summary>
    public static IServiceCollection AddHelpAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection("HelpAssistant").Get<HelpAssistantOptions>() ?? new HelpAssistantOptions();
        services.AddSingleton(options);
        services.AddSingleton<IHelpAssistantModel>(string.Equals(options.Provider, "Anthropic", StringComparison.OrdinalIgnoreCase)
            ? new AnthropicHelpModel(options)
            : new ExtractiveHelpModel());
        services.AddScoped<HelpAssistantService>();
        return services;
    }
}
