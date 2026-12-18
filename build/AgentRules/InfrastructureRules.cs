using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SimpleAgent.Build;

/// <summary>Rejects filesystem, network and database operations in domain code.</summary>
internal static class InfrastructureRules
{
    internal static void Register(CompilationStartAnalysisContext start, bool tests)
    {
        bool models = start.Compilation.AssemblyName == MODEL_ASSEMBLY;
        start.RegisterOperationAction(context =>
        {
            bool model = models || InModels(context.ContainingSymbol.ContainingNamespace);
            if (!model && (tests || !DesktopView(context.ContainingSymbol.ContainingType)))
            {
                return;
            }
            var owner = context.Operation switch
            {
                IInvocationOperation call => call.TargetMethod.ContainingType,
                IMethodReferenceOperation reference => reference.Method.ContainingType,
                IObjectCreationOperation creation => creation.Constructor?.ContainingType,
                IPropertyReferenceOperation property => property.Property.ContainingType,
                _ => null
            };
            for (var type = owner; type is not null; type = type.BaseType)
            {
                if (IsInfrastructure(type) || context.Operation is IInvocationOperation callOp
                    && OpensFile(callOp.TargetMethod) || context.Operation is IMethodReferenceOperation method
                    && OpensFile(method.Method) || context.Operation is IObjectCreationOperation creationOp
                    && OpensPath(creationOp))
                {
                    context.ReportDiagnostic(Diagnostic.Create(model
                        ? AgentRulesAnalyzer.ModelInfrastructure : AgentRulesAnalyzer.DesktopInfrastructure,
                        context.Operation.Syntax.GetLocation(), type.Name));
                    return;
                }
            }
        }, OperationKind.Invocation, OperationKind.ObjectCreation, OperationKind.PropertyReference,
            OperationKind.MethodReference);
    }

    internal static bool DesktopView(INamedTypeSymbol? type)
    {
        for (; type is not null; type = type.ContainingType)
        {
            if (type.Name is not ("SubscriptionState" or "ConversationState" or "DashboardModel")
                && !type.Name.EndsWith("ViewModel", StringComparison.Ordinal))
            {
                continue;
            }
            string scope = type.ContainingNamespace.ToDisplayString();
            return scope == "SealBot" || scope.StartsWith("SealBot.", StringComparison.Ordinal);
        }
        return false;
    }

    private static bool InModels(INamespaceSymbol? scope)
    {
        for (; scope is { IsGlobalNamespace: false }; scope = scope.ContainingNamespace)
        {
            if (scope.Name == "Models" && scope.ToDisplayString() == MODEL_ASSEMBLY)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool OpensPath(IObjectCreationOperation creation) =>
        creation.Constructor?.Parameters.FirstOrDefault()?.Type.SpecialType == SpecialType.System_String
        && creation.Type?.ToDisplayString() is "System.IO.FileStream" or "System.IO.StreamReader"
            or "System.IO.StreamWriter" or "System.Xml.XPath.XPathDocument";

    private static bool OpensFile(IMethodSymbol method) => method.ContainingType.ToDisplayString() switch
    {
        "System.Xml.Linq.XDocument" or "System.Xml.Linq.XElement" or "System.Xml.XmlDocument"
            or "System.Xml.XmlReader" or "System.Xml.XmlWriter" =>
            method.Name is "Load" or "LoadAsync" or "Create" or "Save" or "SaveAsync"
                && method.Parameters.FirstOrDefault()?.Type.SpecialType == SpecialType.System_String,
        "System.IO.Compression.ZipFile" or "System.IO.Compression.ZipFileExtensions" =>
            method.Parameters.Any(parameter => parameter.Type.SpecialType == SpecialType.System_String
                && parameter.Name is "archiveFileName" or "destinationDirectoryName" or "sourceDirectoryName"
                    or "destinationArchiveFileName" or "sourceArchiveFileName" or "destinationFileName"
                    or "sourceFileName"),
        "System.IO.MemoryMappedFiles.MemoryMappedFile" => method.Name == "CreateFromFile"
            && method.Parameters.FirstOrDefault()?.Type.SpecialType == SpecialType.System_String,
        _ => false
    };

    private static bool IsInfrastructure(INamedTypeSymbol type) => type.ContainingNamespace?.ToDisplayString() switch
    {
        "System.IO" => type.Name is "File" or "Directory" or "FileStream" or "FileSystemInfo"
            or "DriveInfo" or "FileSystemWatcher" or "RandomAccess",
        "System.Net.Sockets" => type.Name is "Socket" or "TcpClient" or "TcpListener" or "UdpClient"
            or "NetworkStream" or "SocketTaskExtensions",
        "System.Net.Http" => type.Name is "HttpClient" or "HttpMessageInvoker" or "IHttpClientFactory",
        "System.Net.Http.Json" => type.Name == "HttpClientJsonExtensions",
        "System.Net" => type.Name is "WebRequest" or "WebClient" or "Dns",
        "System.Net.WebSockets" => type.Name is "WebSocket" or "ClientWebSocket",
        "System.Data.Common" => type.Name is "DbConnection" or "DbCommand" or "DbTransaction" or "DbDataSource",
        "System.Data" => type.Name is "IDbConnection" or "IDbCommand" or "IDbTransaction",
        "Microsoft.EntityFrameworkCore" => type.Name is "DbContext" or "DbSet",
        _ => false
    };

    private const string MODEL_ASSEMBLY = "SimpleAgent.Models";
}
