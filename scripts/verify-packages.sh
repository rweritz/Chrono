#!/usr/bin/env bash
# Build the consumer examples with only the packages under test and their dependencies.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p artifacts
work=$(mktemp -d "$PWD/artifacts/package-check.XXXXXXXX")
version=0.0.0-contract
for package in Aion Aion.NodaTime Aion.Formulas Aion.Testing Aion.NodaTime.Testing Aion.EntityFrameworkCore.PostgreSQL; do
    dotnet pack "src/$package" -c Release --artifacts-path "$work/build" -o "$work/feed" -p:Version="$version"
done

# Use an isolated cache to prevent a previously installed Aion from hiding a broken package.
export NUGET_PACKAGES="$work/packages"
cat > "$work/NuGet.Config" <<'EOF'
<configuration>
  <packageSources>
    <clear />
    <add key="contract" value="feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF

for example in Native Noda Combined Formulas Testing NodaTimeTesting Generation NodaTimeGeneration GenerationAndTesting NodaTimeGenerationAndTesting PostgreSQL; do
    project="$work/$example"
    mkdir "$project"
    cp "examples/PackageContracts/$example.cs" "$project/Program.cs"
    {
        echo '<Project Sdk="Microsoft.NET.Sdk">'
        echo '<PropertyGroup><OutputType>Exe</OutputType><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup>'
        echo '<ItemGroup>'
        case "$example" in
            Native|Generation) packages=(Aion) ;;
            Noda|NodaTimeGeneration) packages=(Aion.NodaTime) ;;
            Combined) packages=(Aion Aion.NodaTime) ;;
            Formulas) packages=(Aion.Formulas) ;;
            PostgreSQL) packages=(Aion.EntityFrameworkCore.PostgreSQL) ;;
            Testing|GenerationAndTesting) packages=(Aion.Testing) ;;
            NodaTimeTesting|NodaTimeGenerationAndTesting) packages=(Aion.NodaTime.Testing) ;;
        esac
        for package in "${packages[@]}"; do
            echo "<PackageReference Include=\"$package\" Version=\"$version\" />"
        done
        echo '</ItemGroup></Project>'
    } > "$project/$example.csproj"
    dotnet restore "$project"
    assets="$project/obj/project.assets.json"
    if [[ $example != Noda && $example != Combined && $example != NodaTimeGeneration && $example != NodaTimeTesting &&
        $example != NodaTimeGenerationAndTesting ]] &&
        grep -Eiq '"(Aion\.)?NodaTime[./]' "$assets"; then
        echo "Unexpected NodaTime dependency in native graph" >&2
        exit 1
    fi
    if [[ $example == Generation || $example == NodaTimeGeneration ]] &&
        grep -Eiq '"(Aion(\.NodaTime)?\.Testing|FluentAssertions)/' "$assets"; then
        echo "Unexpected testing dependency in generation graph" >&2
        exit 1
    fi
    if [[ $example == Testing || $example == NodaTimeTesting ]] &&
        grep -Eiq '"(Microsoft\.NET\.Test\.Sdk|xunit[^"/]*)/' "$assets"; then
        echo "Unexpected test runner dependency in testing graph" >&2
        exit 1
    fi
    dotnet run --no-restore -c Release --project "$project"
    echo "$example package contract passed"
done
