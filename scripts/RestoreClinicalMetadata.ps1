$src = "DeepBridge.Core\Models\ClinicalMetadata_MOI.cs.bak"
$dst = "DeepBridge.Core\Models\ClinicalMetadata.cs"
if (-not (Test-Path $src)) { Write-Error "Backup introuvable : $src"; exit 1 }
Copy-Item -Path $src -Destination $dst -Force
Write-Host "Restauré : $dst ? $src"

# Optionnel : affiche les ProjectReference dans le csproj AI pour vérification
Select-String -Path "DeepBridge.AI\DeepBridge.AI.csproj" -Pattern "ProjectReference" -SimpleMatch