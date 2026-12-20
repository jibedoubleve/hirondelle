#tool dotnet:?package=GitVersion.Tool&version=6.8.2
#tool dotnet:?package=GitReleaseManager.Tool&version=0.20.0
#tool dotnet:?package=dotnet-reportgenerator-globaltool&version=5.6.1
#addin nuget:?package=Spectre.Console&version=0.57.2

using Spectre.Console;

var target        = Argument("target", "Default");
var configuration = Argument("configuration", "Release");
var solution      = "./Hirondelle.slnx";
var repoName      = "Hirondelle";
var library       = "./src/Hirondelle/Hirondelle.csproj";
var tool          = "./src/Hirondelle.Cli/Hirondelle.Cli.csproj";
var artifacts     = MakeAbsolute(Directory("./artifacts"));

GitVersion gitVersion = null;

Setup(ctx =>
{
    // https://gitversion.net/docs/usage/cli/arguments
    // https://cakebuild.net/api/Cake.Core.Tooling/ToolSettings/50AAB3A8
    gitVersion = GitVersion(new GitVersionSettings
    {
        OutputType = GitVersionOutput.Json,
        Verbosity  = GitVersionVerbosity.Verbose,
    });

    AnsiConsole.Write(
        new FigletText(repoName)
            .LeftJustified()
            .Color(Color.Red));

    Information("Configuration             : {0}", configuration);
    Information("Branch                    : {0}", gitVersion.BranchName);
    Information("Informational      Version: {0}", gitVersion.InformationalVersion);
    Information("SemVer             Version: {0}", gitVersion.SemVer);
    Information("AssemblySemVer     Version: {0}", gitVersion.AssemblySemVer);
    Information("AssemblySemFileVer Version: {0}", gitVersion.AssemblySemFileVer);
    Information("MajorMinorPatch    Version: {0}", gitVersion.MajorMinorPatch);
    Information("Package            Version: {0}", gitVersion.SemVer);
});

Task("Clean")
    .Does(() => CleanDirectories("./src/**/bin/" + configuration));

Task("Restore")
    .IsDependentOn("Clean")
    .Does(() => DotNetRestore(solution));

Task("Build")
    .IsDependentOn("Restore")
    .Does(() => DotNetBuild(solution, new DotNetBuildSettings
    {
        Configuration   = configuration,
        NoRestore       = true,
        MSBuildSettings = new DotNetMSBuildSettings()
            .SetVersion(gitVersion.SemVer)
            .SetAssemblyVersion(gitVersion.AssemblySemVer)
            .SetFileVersion(gitVersion.AssemblySemFileVer)
            .SetInformationalVersion(gitVersion.InformationalVersion)
    }));

Task("Test")
    .IsDependentOn("Build")
    .Does(() => DotNetTest(solution, new DotNetTestSettings
    {
        Configuration = configuration,
        NoBuild       = true
    }));

// Runs the tests with Microsoft Code Coverage, then turns the Cobertura file into an HTML report.
// Open ./coveragereport/index.html once done.
Task("Coverage")
    .IsDependentOn("Build")
    .Does(() =>
{
    var resultsDirectory = MakeAbsolute(Directory("./TestResults"));
    var reportDirectory  = MakeAbsolute(Directory("./coveragereport"));
    var coverageFile     = resultsDirectory.CombineWithFilePath("coverage.cobertura.xml");

    CleanDirectories(new[] { resultsDirectory, reportDirectory });

    DotNetTest(solution, new DotNetTestSettings
    {
        Configuration    = configuration,
        NoBuild          = true,
        ArgumentCustomization = args => args
            .Append("--results-directory").AppendQuoted(resultsDirectory.FullPath)
            .Append("--coverage")
            .Append("--coverage-output-format cobertura")
            .Append("--coverage-output").AppendQuoted(coverageFile.GetFilename().FullPath)
    });

    ReportGenerator(coverageFile, reportDirectory, new ReportGeneratorSettings
    {
        // Cobertura: the filtered coverage file read by the CI summary (coveragereport/Cobertura.xml).
        ReportTypes  = new[] { ReportGeneratorReportType.Html, ReportGeneratorReportType.TextSummary, ReportGeneratorReportType.Cobertura },
        // Code emitted by the [GeneratedRegex] source generator is not ours to test.
        ClassFilters = new[] { "-System.Text.RegularExpressions.Generated*" }
    });

    Information(System.IO.File.ReadAllText(reportDirectory.CombineWithFilePath("Summary.txt").FullPath));
    Information("Coverage report: {0}", reportDirectory.CombineWithFilePath("index.html"));
});

// Packs the library and the dotnet tool (.nupkg + .snupkg) into ./artifacts with the version
// computed by GitVersion, then checks the library package content. Nothing is published.
Task("Pack")
    .IsDependentOn("Build")
    .Does(() =>
{
    CleanDirectory(artifacts);

    // Both packages share the version: one release publishes both.
    foreach (var project in new[] { library, tool })
    {
        DotNetPack(project, new DotNetPackSettings
        {
            Configuration   = configuration,
            NoBuild         = true,
            NoRestore       = true,
            OutputDirectory = artifacts,
            MSBuildSettings = new DotNetMSBuildSettings()
                // SemVer (0.4.0-beta.3), not NuGetVersion: GitVersion's NuGetVersion is the legacy
                // NuGet v1 format (0.4.0-beta0003), useless since NuGet supports SemVer 2.0.
                .WithProperty("PackageVersion", gitVersion.SemVer)
        });
    }

    // Only the library ships a .targets: the tool package is not checked.
    CheckPackageContent(GetPackage("Hirondelle"));
    foreach (var package in GetPackages())
    {
        Information("Package: {0}", package);
    }
});

// Run by the CI: tests with coverage, then the package. Build runs once.
Task("CI")
    .IsDependentOn("Coverage")
    .IsDependentOn("Pack");

// Creates (or updates) the draft pre-release of the milestone named after the next version.
// Run by the CI after each push on master; the final release is published manually on GitHub.
Task("Release-Draft")
    .Does(() =>
{
    var token = EnvironmentVariable("GITHUB_TOKEN")
        ?? throw new CakeException("GITHUB_TOKEN is required to create the release draft.");
    var repository = (EnvironmentVariable("GITHUB_REPOSITORY") ?? "jibedoubleve/hirondelle").Split('/');
    var milestone  = gitVersion.MajorMinorPatch;
    var releaseBranch = "master";

    if (!MilestoneExists(token, repository[0], repository[1], milestone))
    {
        Warning("No milestone named '{0}': no release draft is created.", milestone);
        return;
    }

    Information("Draft pre-release {0} targeting {1} (built from {2})", milestone, releaseBranch, gitVersion.Sha);

    GitReleaseManagerCreate(token, repository[0], repository[1], new GitReleaseManagerCreateSettings
    {
        Milestone       = milestone,
        Name            = milestone,
        Prerelease      = true,
        // A branch, not the SHA: GitHub requires the 'workflows' permission (which GITHUB_TOKEN
        // cannot have) for a release targeting a SHA that modifies a workflow file.
        // The tag is created on the head of the branch when the release is published.
        TargetCommitish = releaseBranch
    });
});

// Pushes the packages (each .nupkg, and the .snupkg next to it) to nuget.org.
// Run by the publish workflow when a GitHub release is published, on the commit of its tag.
// A published version can never be replaced (only unlisted): nothing is pushed unless the
// package version is exactly the release tag, and the GitHub pre-release flag agrees with it.
Task("Publish")
    .IsDependentOn("Test")
    .IsDependentOn("Pack")
    .Does(() =>
{
    var apiKey = EnvironmentVariable("NUGET_API_KEY")
        ?? throw new CakeException("NUGET_API_KEY is required to publish the package.");
    var tag = EnvironmentVariable("RELEASE_TAG")
        ?? throw new CakeException("RELEASE_TAG is required to publish the package.");
    var isPrerelease = EnvironmentVariable("RELEASE_PRERELEASE") == "true";

    var version = gitVersion.SemVer;
    if (version != tag.TrimStart('v', 'V'))
    {
        throw new CakeException(
            $"The package version '{version}' is not the release tag '{tag}': nothing is published.");
    }

    var hasLabel = version.Contains('-');
    if (hasLabel != isPrerelease)
    {
        throw new CakeException(isPrerelease
            ? $"The release is a pre-release but its tag '{tag}' has no label (e.g. {tag}-rc.1): it would be published as a stable version."
            : $"The release is final but its tag '{tag}' has a label: untick 'pre-release' only for a X.Y.Z tag.");
    }

    // The library first: the tool depends on it.
    foreach (var package in new[] { GetPackage("Hirondelle"), GetPackage("Hirondelle.Cli") })
    {
        Information("Publishing {0} to nuget.org", package.GetFilename());

        DotNetNuGetPush(package, new DotNetNuGetPushSettings
        {
            Source        = "https://api.nuget.org/v3/index.json",
            ApiKey        = apiKey,
            // Re-running the workflow after a successful push must not fail on the existing version.
            SkipDuplicate = true
        });
    }
});

Task("Default").IsDependentOn("Test");

RunTarget(target);

// The .nupkg files in ./artifacts (the .snupkg are pushed along with them).
FilePath[] GetPackages() => GetFiles($"{artifacts}/*.nupkg").ToArray();

// The .nupkg of a package id: the name is "<id>.<version>.nupkg", so "Hirondelle." also
// matches "Hirondelle.Cli.<version>.nupkg"; the version starts with a digit, the id suffix does not.
FilePath GetPackage(string packageId) => GetPackages()
    .Single(p => System.Text.RegularExpressions.Regex.IsMatch(
        p.GetFilename().FullPath,
        $@"^{System.Text.RegularExpressions.Regex.Escape(packageId)}\.\d"));

// NuGet only imports a .targets named after the package id: if the package is renamed without
// renaming the file, the consumer's scripts silently stop being embedded. The id is read from
// the .nuspec inside the package, so the check follows any rename.
void CheckPackageContent(FilePath package)
{
    using var zip = System.IO.Compression.ZipFile.OpenRead(package.FullPath);

    var nuspec = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec") && !e.FullName.Contains('/'));
    string packageId;
    using (var stream = nuspec.Open())
    {
        var document = System.Xml.Linq.XDocument.Load(stream);
        packageId = document.Descendants().First(e => e.Name.LocalName == "id").Value;
    }

    var expected = new[] { $"build/{packageId}.targets", $"buildTransitive/{packageId}.targets" };
    var missing  = expected
        .Where(path => !zip.Entries.Any(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase)))
        .ToArray();

    if (missing.Any())
    {
        throw new CakeException(
            $"Package '{packageId}' is missing {string.Join(", ", missing)}: " +
            "NuGet only imports a .targets named after the package id.");
    }

    Information("Package content checked: {0}", string.Join(", ", expected));
}

// A commit that does not belong to a planned version (e.g. tooling) has no milestone:
// in that case the release draft is skipped instead of failing the build.
bool MilestoneExists(string token, string owner, string repository, string title)
{
    using var client = new System.Net.Http.HttpClient();
    client.DefaultRequestHeaders.UserAgent.ParseAdd("hirondelle-build");
    client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

    var json = client
        .GetStringAsync($"https://api.github.com/repos/{owner}/{repository}/milestones?state=all&per_page=100")
        .GetAwaiter()
        .GetResult();

    using var document = System.Text.Json.JsonDocument.Parse(json);
    return document.RootElement
        .EnumerateArray()
        .Any(m => m.GetProperty("title").GetString() == title);
}
