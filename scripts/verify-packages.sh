#!/usr/bin/env bash
# Build the consumer examples with only the packages under test and their dependencies.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p artifacts
work=$(mktemp -d "$PWD/artifacts/package-check.XXXXXXXX")
version=0.0.0-contract
for package in Chrono.TimeSeries Chrono.TimeSeries.NodaTime Chrono.TimeSeries.Formulas; do
    dotnet pack "src/$package" -c Release --artifacts-path "$work/build" -o "$work/feed" -p:Version="$version"
done

# Use an isolated cache to prevent a previously installed Chrono from hiding a broken package.
export NUGET_PACKAGES="$work/packages"
for example in Native Noda Combined Formulas; do
    project="$work/$example"
    mkdir "$project"
    cp "examples/PackageContracts/$example.cs" "$project/Program.cs"
    {
        echo '<Project Sdk="Microsoft.NET.Sdk">'
        echo '<PropertyGroup><OutputType>Exe</OutputType><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup>'
        echo '<ItemGroup>'
        if [[ $example == Formulas ]]; then
            echo "<PackageReference Include=\"Chrono.TimeSeries.Formulas\" Version=\"$version\" />"
        elif [[ $example != Noda ]]; then
            echo "<PackageReference Include=\"Chrono.TimeSeries\" Version=\"$version\" />"
        fi
        if [[ $example == Noda || $example == Combined ]]; then
            echo "<PackageReference Include=\"Chrono.TimeSeries.NodaTime\" Version=\"$version\" />"
        fi
        echo '</ItemGroup></Project>'
    } > "$project/$example.csproj"
    dotnet restore "$project" --source "$work/feed" --source https://api.nuget.org/v3/index.json
    if [[ $example == Native ]] && grep -iq nodatime "$project/obj/project.assets.json"; then
        echo "Unexpected NodaTime dependency in native graph" >&2
        exit 1
    fi
    dotnet run --no-restore -c Release --project "$project"
    echo "$example package contract passed"
done
