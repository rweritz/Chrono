#!/usr/bin/env bash
# Build the consumer examples with only the packages under test and their dependencies.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p artifacts
work=$(mktemp -d "$PWD/artifacts/package-check.XXXXXXXX")
version=0.0.0-contract
for package in Aion Aion.NodaTime Aion.Formulas Aion.Assertions Aion.NodaTime.Assertions Aion.EntityFrameworkCore.PostgreSQL; do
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

for example in Native Noda Combined Formulas Assertions NodaTimeAssertions Generation NodaTimeGeneration GenerationAndAssertions NodaTimeGenerationAndAssertions PostgreSQL; do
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
            Assertions|GenerationAndAssertions) packages=(Aion.Assertions) ;;
            NodaTimeAssertions|NodaTimeGenerationAndAssertions) packages=(Aion.NodaTime.Assertions) ;;
        esac
        uses_nodatime=false
        for package in "${packages[@]}"; do
            case "$package" in
                Aion.NodaTime|Aion.NodaTime.*) uses_nodatime=true ;;
            esac
            echo "<PackageReference Include=\"$package\" Version=\"$version\" />"
        done
        echo '</ItemGroup></Project>'
    } > "$project/$example.csproj"
    dotnet restore "$project"
    assets="$project/obj/project.assets.json"
    if [[ $uses_nodatime == false ]] &&
        grep -Eiq '"(Aion\.)?NodaTime[./]' "$assets"; then
        echo "Unexpected NodaTime dependency in native graph" >&2
        exit 1
    fi
    if grep -Eiq '"Aion(\.NodaTime)?\.Testing/' "$assets"; then
        echo "Unexpected legacy assertion dependency in $example graph" >&2
        exit 1
    fi
    if [[ $example == Generation || $example == NodaTimeGeneration ]] &&
        grep -Eiq '"(Aion(\.NodaTime)?\.Assertions|FluentAssertions)/' "$assets"; then
        echo "Unexpected assertion dependency in generation graph" >&2
        exit 1
    fi
    if [[ $example == Assertions || $example == NodaTimeAssertions ]] &&
        grep -Eiq '"(Microsoft\.NET\.Test\.Sdk|xunit[^"/]*)/' "$assets"; then
        echo "Unexpected test runner dependency in assertion graph" >&2
        exit 1
    fi
    dotnet run --no-restore -c Release --project "$project"
    echo "$example package contract passed"
done
