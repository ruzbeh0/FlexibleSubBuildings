# Upgrade link regression checks

Run from the FlexibleSubBuildings project directory with .NET 11:

```powershell
dotnet run --project tests/UpgradeLinksRegression/UpgradeLinksRegression.csproj --configuration Release
```

The harness compiles the production system against engine contract doubles. Its 29 checks cover city/editor load hooks, late parents and upgrades, reset or removed buffers, changed eligibility, duplicate prevention, school/service category separation, ignored/deleted/non-prefab entities, and fixed/internal extension restrictions. Borrowed buffer handles throw after a structural change, reproducing the invalidation risk that buffer preparation avoids.

These are regression checks, not a live Unity test. Query chunk versions, native ECS safety, actual prefab replacement and saved cities still need in-game validation. The mod's official build is checked separately against the installed 1.7.0f1 assemblies.
