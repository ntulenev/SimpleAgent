using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Architecture")]
public sealed class ProjectBoundaryTests
{
    [Fact]
    public void TaskValuesAndWorkflowsRemainIndependentOfTheHost()
    {
        var models = typeof(SimpleAgent.Models.Tasks.SourceId).Assembly;
        Assert.Same(models, typeof(SimpleAgent.Hosting.WorkSource).Assembly);
        Assert.Same(models, typeof(SimpleAgent.Hosting.WorkSnapshot).Assembly);
        Assert.Same(typeof(SimpleAgent.Hosting.WorkSnapshot), typeof(SimpleAgent.Hosting.WorkItem).BaseType);
        Assert.Same(typeof(SimpleAgent.Logic.ResearchRunner).Assembly,
            typeof(SimpleAgent.Logic.TaskTransitions).Assembly);
        Assert.Same(models, typeof(SimpleAgent.Hosting.WorkBudget).Assembly);
        Assert.Same(models, typeof(SimpleAgent.Hosting.WorkRequest).Assembly);
        var logic = typeof(SimpleAgent.Logic.TaskWorkflows).Assembly;
        Assert.Same(typeof(SimpleAgent.Logic.ResearchRunner).Assembly, logic);
        var reviewer = typeof(SimpleAgent.Logic.IReviewAgent);
        Assert.Same(typeof(SimpleAgent.Abstractions.IAgentRunner).Assembly, reviewer.Assembly);
        Assert.Contains(reviewer, logic.GetForwardedTypes());
        Assert.DoesNotContain(logic.GetReferencedAssemblies(), reference => reference.Name == "SimpleAgent.Hosting");
    }

    [Fact]
    public void OnlyFrameworkBoundContractsRemainInLogic()
    {
        Type[] expected =
        [
            typeof(SimpleAgent.Logic.IAgentSessionStore),
            typeof(SimpleAgent.Skills.ISkillLoader),
            typeof(SimpleAgent.Logic.IReviewFormat)
        ];
        var logic = typeof(SimpleAgent.Logic.ResearchRunner).Assembly;
        var contracts = logic.GetExportedTypes().Where(type => type.IsInterface).ToArray();
        Assert.Equal(expected.OrderBy(type => type.Name), contracts.OrderBy(type => type.Name));
        foreach (var contract in contracts)
        {
            var signatures = contract.GetMethods().SelectMany(method =>
                method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType));
            Assert.Contains(signatures, type => type.Namespace is "Microsoft.Agents.AI" or "Microsoft.Extensions.AI");
        }
    }

    [Fact]
    public void EveryProjectHasExplicitDependencyAndPackageBoundaries()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SimpleAgent.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var projects = Directory.EnumerateDirectories(Path.Combine(root.FullName, "src"))
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj"))
            .Where(file => !file.EndsWith("_wpftmp.csproj", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(file => Path.GetFileNameWithoutExtension(file));
        Assert.Equal(_dependencies.Keys.Order(), projects.Keys.Order());
        foreach (var (name, path) in projects)
        {
            var project = XDocument.Load(path);
            var declared = project.Descendants("ProjectReference")
                .Select(reference => Path.GetFileNameWithoutExtension(reference.Attribute("Include")!.Value));
            Assert.Empty(declared.Except(_dependencies[name]));
            var packages = project.Descendants("PackageReference").Select(item => item.Attribute("Include")!.Value);
            Assert.Empty(packages.Except(_packages[name]));

            // The WPF executable has its own test host. The stdio fixture is copied as an executable.
            if (name == "SealBot")
            {
                continue;
            }

            var assembly = name == "ResearchMcp"
                ? Assembly.LoadFile(Path.Combine(AppContext.BaseDirectory, "research-mcp", "ResearchMcp.dll"))
                : Assembly.Load(name);
            var compiled = assembly.GetReferencedAssemblies().Select(reference => reference.Name!);
            Assert.Empty(compiled.Where(projects.ContainsKey).Except(_dependencies[name]));
        }
    }

    private static readonly Dictionary<string, string[]> _dependencies = new()
    {
        ["ResearchMcp"] = [],
        ["ResearchMcp.Http"] = [],
        ["SealBot"] = ["SimpleAgent.Hosting"],
        ["SimpleAgent"] = ["SimpleAgent.Hosting", "SimpleAgent.Abstractions", "SimpleAgent.Models",
            "SimpleAgent.Logic", "SimpleAgent.OpenAI", "SimpleAgent.Skills"],
        ["SimpleAgent.Abstractions"] = ["SimpleAgent.Models"],
        ["SimpleAgent.Documents"] = ["SimpleAgent.Abstractions", "SimpleAgent.Models"],
        ["SimpleAgent.Hosting"] = ["SimpleAgent.Mcp", "SimpleAgent.Web", "SimpleAgent.Documents",
            "SimpleAgent.Tools", "SimpleAgent.Abstractions", "SimpleAgent.Logic", "SimpleAgent.OpenAI",
            "SimpleAgent.Models", "SimpleAgent.Skills"],
        ["SimpleAgent.Logic"] = ["SimpleAgent.Models", "SimpleAgent.Abstractions"],
        ["SimpleAgent.Skills"] = ["SimpleAgent.Abstractions", "SimpleAgent.Logic"],
        ["SimpleAgent.Mcp"] = ["SimpleAgent.Abstractions", "SimpleAgent.Models"],
        ["SimpleAgent.Models"] = [],
        ["SimpleAgent.OpenAI"] = ["SimpleAgent.Presentation", "SimpleAgent.Tools", "SimpleAgent.Models",
            "SimpleAgent.Abstractions"],
        ["SimpleAgent.Presentation"] = ["SimpleAgent.Models"],
        ["SimpleAgent.Tools"] = ["SimpleAgent.Models", "SimpleAgent.Abstractions"],
        ["SimpleAgent.Web"] = ["SimpleAgent.Abstractions", "SimpleAgent.Models"],
    };

    private static readonly Dictionary<string, string[]> _packages = new()
    {
        ["ResearchMcp"] = ["Microsoft.Extensions.Hosting", "ModelContextProtocol"],
        ["ResearchMcp.Http"] = ["ModelContextProtocol.AspNetCore"],
        ["SealBot"] = ["Markdig"],
        ["SimpleAgent"] = ["Microsoft.Extensions.Hosting", "Microsoft.Extensions.AI.Evaluation",
            "Microsoft.Extensions.AI.Evaluation.Reporting", "Spectre.Console"],
        ["SimpleAgent.Abstractions"] = [],
        ["SimpleAgent.Documents"] = ["SQLitePCLRaw.bundle_e_sqlite3", "DocumentFormat.OpenXml", "ExcelDataReader",
            "NAudio.Core", "NLayer", "PDFtoImage", "TesseractOCR", "Tesseract.Data.English", "PdfPig", "SkiaSharp",
            "SkiaSharp.NativeAssets.Linux.NoDependencies"],
        ["SimpleAgent.Hosting"] = ["Microsoft.Data.Sqlite.Core", "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.Http.Resilience",
            "OpenTelemetry.Extensions.Hosting",
            "OpenTelemetry.Exporter.OpenTelemetryProtocol"],
        ["SimpleAgent.Skills"] = ["Microsoft.Agents.AI.Harness"],
        ["SimpleAgent.Logic"] = ["Microsoft.Agents.AI.Harness", "Microsoft.Agents.AI.Workflows",
            "Microsoft.Extensions.AI",
            "Microsoft.Extensions.Options", "Microsoft.Extensions.Logging.Abstractions"],
        ["SimpleAgent.Mcp"] = ["ModelContextProtocol.Core", "Microsoft.Extensions.Options"],
        ["SimpleAgent.Models"] = [],
        ["SimpleAgent.OpenAI"] = ["Microsoft.ML.Tokenizers", "Microsoft.ML.Tokenizers.Data.O200kBase",
            "NAudio.Core", "Microsoft.Extensions.Options", "Microsoft.Extensions.AI.OpenAI",
            "Microsoft.Agents.AI.Abstractions"],
        ["SimpleAgent.Presentation"] = [],
        ["SimpleAgent.Tools"] = ["Microsoft.Extensions.AI.Abstractions"],
        ["SimpleAgent.Web"] = ["Microsoft.Playwright", "AngleSharp", "Microsoft.Extensions.Http.Resilience"],
    };
}
