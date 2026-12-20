using System.Reflection;

namespace PersonalRAGSystem.Architecture.Tests;

public sealed class CleanArchitectureDependencyTests
{
    private static readonly Assembly DomainAssembly =
        typeof(Domain.Entities.KnowledgeDocument).Assembly;

    private static readonly Assembly ApplicationAssembly =
        typeof(Application.DependencyInjection).Assembly;

    private static readonly Assembly InfrastructureAssembly =
        typeof(Infrastructure.DependencyInjection).Assembly;

    private static readonly Assembly PresentationCoreAssembly =
        typeof(Presentation.Core.ViewModels.MainWindowViewModel).Assembly;

    [Fact]
    public void Domain_ShouldNotReferenceApplicationInfrastructureOrPresentation()
    {
        var referenced = DomainAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.DoesNotContain("PersonalRAGSystem.Application", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Infrastructure", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Core", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Wpf", referenced);
        Assert.DoesNotContain("Microsoft.Extensions.DependencyInjection", referenced);
    }

    [Fact]
    public void Application_ShouldNotReferenceInfrastructureOrPresentation()
    {
        var referenced = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.Contains("PersonalRAGSystem.Domain", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Infrastructure", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Core", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Wpf", referenced);
    }

    [Fact]
    public void Infrastructure_ShouldNotReferencePresentation()
    {
        var referenced = InfrastructureAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Core", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Wpf", referenced);
    }

    [Fact]
    public void PresentationCore_ShouldNotReferenceInfrastructureOrWpf()
    {
        var referenced = PresentationCoreAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.DoesNotContain("PersonalRAGSystem.Infrastructure", referenced);
        Assert.DoesNotContain("PersonalRAGSystem.Presentation.Wpf", referenced);
        Assert.DoesNotContain("PresentationFramework", referenced);
    }
}
