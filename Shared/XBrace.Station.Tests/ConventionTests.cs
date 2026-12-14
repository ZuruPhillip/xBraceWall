using Microsoft.Extensions.DependencyInjection;
using XBrace.Station.Extensions;
using Xunit;

namespace XBrace.Station.Tests
{
    public sealed class ConventionTests
    {
        [Fact]
        public void RegistersOnlyTypesInTheAssemblyConventions()
        {
            var services = new ServiceCollection();
            services.AddConventionalServices(typeof(ConventionTests).Assembly);
            using var provider = services.BuildServiceProvider();
            Assert.IsType<Services.Application.SampleAppService>(
                provider.GetRequiredService<Services.Application.ISampleAppService>());
            Assert.IsType<Services.SampleService>(provider.GetRequiredService<Services.ISampleService>());
            Assert.NotSame(provider.GetRequiredService<Views.SamplePage>(), provider.GetRequiredService<Views.SamplePage>());
            Assert.NotNull(provider.GetService<ViewModels.SampleViewModel>());
            Assert.Null(provider.GetService<ViewsExtra.ExcludedPage>());
        }
    }
}

namespace XBrace.Station.Tests.Services.Application
{
    public interface ISampleAppService { }
    public sealed class SampleAppService : ISampleAppService { }
}

namespace XBrace.Station.Tests.Services
{
    public interface ISampleService { }
    public sealed class SampleService : ISampleService { }
}

namespace XBrace.Station.Tests.Views
{
    public sealed class SamplePage { }
}

namespace XBrace.Station.Tests.ViewModels
{
    public sealed class SampleViewModel { }
}

namespace XBrace.Station.Tests.ViewsExtra
{
    public sealed class ExcludedPage { }
}
