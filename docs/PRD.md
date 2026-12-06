Markdown
# Gw2RotationHelper — Discovery, Arquitetura & Setup (Blish HUD)

## 1. Diagnóstico Técnico e Viabilidade

Criar um assistente de rotação estilo **Hekili** (WoW) para **Guild Wars 2** é totalmente viável e permitido pelos Termos de Uso da ArenaNet, desde que o módulo seja estritamente **visual/passivo** (sem automação de teclas ou leitura de memória não autorizada).

### Diferença Arquitetural: WoW vs. Guild Wars 2
- **WoW (Hekili):** Funciona como um motor de prioridades em tempo real (*APL — Action Priority List*), pois a API Lua expõe cooldowns, recursos e buffs/debuffs ativos a cada frame.
- **Guild Wars 2:** O jogo não expõe cooldowns restantes nem buffs/debuffs do alvo externamente. Portanto, o assistente opera como uma **Fila Sequencial Orientada a Eventos (*Event-Driven Lookahead Queue*)** com regras de tolerância a pulos (*lookahead*) e reset automático fora de combate.

### Fontes de Dados Disponíveis
1. **GW2 Web API (REST via `Gw2Sharp`):** Contexto estático e metadados (`/v2/skills`, `/v2/traits`, `/v2/characters/:id/buildtabs/active`) para obter nomes, slots e ícones oficiais.
2. **MumbleLink API (60Hz nativo no Blish HUD):** Estado em tempo real do jogador (`CharacterName`, `Profession`, `Specialization`, `IsInCombat`) para detectar troca de personagem e resetar a rotação ao sair de combate.
3. **InputService (Blish HUD) / ArcDPS Bridge:**
   - **V1 (MVP):** Hook passivo de teclado via `InputService` do Blish HUD para avançar a fila conforme o jogador pressiona as teclas mapeadas.
   - **V2 (Futuro):** Integração via `ArcDPS Bridge` escutando eventos reais de ativação de skill (`CBTS_ACTIVATION`).

---

## 2. Escopo do Produto

### V1 — MVP (Foco Atual)
- **Overlay Estilo Hekili:** Barra transparente, arrastável e travável na tela exibindo a **skill atual em destaque** (ícone maior + atalho do teclado) e as **próximas 3 skills** da fila deslizando para a esquerda.
- **Editor via Texto Livre (DSL):** Interface no Blish HUD para criar/editar perfis de rotação por build colando diretamente o formato usado em guias da comunidade (Snow Crows, Metabattle, Hardstuck).
- **Resolução Automática de Skills e Ícones:** Download e cache local das skills da profissão via `/v2/skills` para traduzir nomes e posições de armas/kits em ícones oficiais instantaneamente.
- **Resiliência da Fila:**
  - *Lookahead Matcher:* Se o jogador pular 1 skill e apertar a seguinte (`CurrentIndex + 1`), o ponteiro avança automaticamente sem travar a fila.
  - *Out-of-Combat Reset:* Volta para o início da rotação após `X` segundos fora de combate.

### V2 — Evolução
- Confirmação de conjuração via eventos de combate do **ArcDPS** (`ArcDPS Bridge`).
- Importador automático de benchmarks via link do **`dps.report`** (`/getJson?permalink=...`).
- Troca automática de perfil de rotação ao detectar mudança de *Build Template* via `/v2/characters/:id/buildtabs/active`.
- Gravador *in-game* no Golem (*Special Forces Training Area*).

---

## 3. Especificação da DSL de Rotação (V1)

O parser deve interpretar textos colados diretamente dos guias, como este exemplo:

```text
Flux State > Evolve (F5)
Plasmatic State
Morph Skill: Obliterate
Spear 3 > 2 > 5
Flamethrower 2 > 3 > 5 > 4
Morph Skill: Demolish/Shred
Regras de Parsing
Separadores Sequenciais: Tanto > quanto quebras de linha (\n) separam passos sequenciais (RotationStep).

Normalização de Nomes: Remover prefixos descritivos ("Morph Skill:", "Toolbelt:") e anotações entre parênteses ("(F5)") antes de buscar a skill no catálogo da profissão.

Expansão de Arma e Kit (<Arma/Kit> <Slots>):

Spear 3 > 2 > 5 expande para Weapon3, Weapon2, Weapon5 da arma equipada.

Flamethrower 2 > 3 > 5 > 4 injeta o passo de equipar o kit (Flamethrower Kit) caso o passo anterior não pertencesse a esse kit, seguido pelas skills 2, 3, 5 e 4 do kit.

Skills Alternativas (/):

Demolish/Shred gera um passo com PrimarySkillId e AlternativeSkillIds, exibindo o ícone principal com indicador visual e avançando a fila se qualquer uma das opções for acionada.

4. Arquitetura do Módulo (C# / .NET Framework 4.8)
Framework: Blish HUD (net48 + BlishHUD NuGet + Gw2Sharp).

Convenções: Todo o código-fonte, classes, métodos e comentários escritos em inglês. UI construída 100% via controles nativos do Blish HUD.

Plaintext
Gw2RotationHelper/
├── manifest.json                 # Metadados e permissões do módulo Blish HUD
├── Gw2RotationHelper.csproj      # Target net48 com ReferenceAssemblies
├── Module.cs                     # Entrypoint (Load, Update, Unload)
├── Models/
│   ├── RotationProfile.cs        # Nome da build, profissão, texto bruto (DSL), lista de steps
│   ├── RotationStep.cs           # SkillId, AltSkillIds, Name, IconAsset, KeybindSlot
│   └── CachedSkill.cs            # Modelo leve para persistência JSON local de /v2/skills
├── Parsers/
│   └── RotationDslParser.cs      # Converte texto livre (Snow Crows/Metabattle) -> List<RotationStep>
├── Services/
│   ├── SkillCatalogService.cs    # Fetch e cache local de skills via Gw2Sharp
│   ├── KeybindService.cs         # Mapeamento de teclas por slot (Weapon1..5, Heal, Util1..3, Elite, F1..F5)
│   └── RotationEngine.cs         # Máquina de estados da fila, lookahead e reset out-of-combat
├── Controls/
│   ├── HekiliQueueOverlay.cs     # Overlay transparente com 1 ícone principal + 3 próximos
│   └── RotationEditorWindow.cs   # Janela de gerenciamento de builds, editor de texto e keybinds
└── scripts/
    └── build-deploy.ps1          # Compila, empacota o .bhm e copia para a pasta do Blish HUD
5. Setup de Ambiente (Enxuto para Cursor + Claude Code)
Não é necessário instalar o Visual Studio IDE completo. Todo o fluxo de build e deploy funciona via CLI.

Passo 1: Instalar o .NET SDK via Terminal
No PowerShell (Windows):

PowerShell
winget install Microsoft.DotNet.SDK.8
Passo 2: Instalar o Template do Blish HUD e Criar o Projeto
PowerShell
dotnet new install BlishHUD.Module.Template
mkdir Gw2RotationHelper
cd Gw2RotationHelper
dotnet new blishhud-module -n Gw2RotationHelper
Passo 3: Habilitar Compilação net48 sem Visual Studio
No arquivo Gw2RotationHelper.csproj, garanta a presença do pacote Microsoft.NETFramework.ReferenceAssemblies:

XML
<ItemGroup>
  <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" PrivateAssets="All" Version="1.0.3"/>
</ItemGroup>
Passo 4: Criar o Script de Build & Hot-Deploy (scripts/build-deploy.ps1)
Um módulo .bhm é um .zip renomeado contendo a .dll, o manifest.json e a pasta ref/ (quando houver):

PowerShell
$ErrorActionPreference = "Stop"

$ProjectName = "Gw2RotationHelper"
$BuildDir = "bin\Release\net48"
$DistDir = "dist"
$BlishModulesDir = "$env:USERPROFILE\Documents\Guild Wars 2\addons\blishhud\modules"

# 1. Build Release
dotnet build -c Release

# 2. Preparar pasta de empacotamento
if (Test-Path $DistDir) { Remove-Item$DistDir -Recurse -Force }
New-Item -ItemType Directory -Path $DistDir | Out-Null

Copy-Item "$BuildDir\$ProjectName.dll" -Destination $DistDir
Copy-Item "manifest.json" -Destination $DistDir
if (Test-Path "ref") { Copy-Item "ref" -Destination $DistDir -Recurse }

# 3. Gerar arquivo .bhm (ZIP renomeado)
$ZipPath = "$DistDir\$ProjectName.zip"
$BhmPath = "$DistDir\$ProjectName.bhm"
Compress-Archive -Path "$DistDir\*" -DestinationPath $ZipPath -Force
Move-Item -Path $ZipPath -Destination$BhmPath -Force

# 4. Deploy na pasta de módulos do Blish HUD
if (Test-Path $BlishModulesDir) {
    Copy-Item $BhmPath -Destination "$BlishModulesDir\$ProjectName.bhm" -Force
    Write-Host "Deploy concluido em: $BlishModulesDir\$ProjectName.bhm" -ForegroundColor Green
} else {
    Write-Warning "Pasta de modulos do Blish HUD nao encontrada em: $BlishModulesDir"
}
Passo 5: Executar o Blish HUD em Modo Debug (Hot-Reload)
Inicie o Blish HUD passando --debug:

PowerShell
& "C:\Caminho\Para\Blish HUD.exe" --debug
Isso habilita o botão Reload Module dentro do jogo para testar cada alteração instantaneamente sem fechar o Guild Wars 2.

6. Diretrizes de Execução para o Claude Code (Cursor)
Validação Obrigatória: Após cada implementação ou refatoração, executar powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1 para validar a compilação net48 e atualizar o .bhm.

Conformidade ToS: Nunca enviar inputs simulados ao jogo nem ler memória externa. Usar estritamente Gw2Mumble, Gw2ApiManager (Gw2Sharp) e InputService passivo do Blish HUD.

UI Nativa: Utilizar apenas controles nativos do Blish HUD (WindowBase2, StandardButton, MultilineTextBox, Panel, Image).

Ordem de Implementação da V1:

Etapa 1 — Fundação & Build: Configurar .csproj, manifest.json e scripts/build-deploy.ps1, validando o primeiro deploy limpo.

Etapa 2 — Catálogo & Parser: Implementar SkillCatalogService (cache local de /v2/skills) e RotationDslParser (suportando cadeias >, armas/kits Spear 3 > 2 > 5, kits automáticos e alternativas A/B).

Etapa 3 — Motor da Fila: Implementar KeybindService e RotationEngine com avanço por tecla, lookahead de 1 passo e reset automático ao sair de combate.

Etapa 4 — Interface Overlay & Editor: Implementar HekiliQueueOverlay (4 ícones horizontais com destaque no atual e label de tecla) e RotationEditorWindow (criação/edição de builds e configuração de keybinds).

### Especificação do `KeybindService` (Auto-Import XML do GW2)
- **Diretório Monitorado:** `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Guild Wars 2", "InputBinds")`.
- **Carregamento Automático:**
  - Na inicialização do módulo, localizar automaticamente arquivos `*.xml` nesse diretório, priorizando o arquivo modificado mais recentemente (`LastWriteTimeUtc`).
  - Parsear o XML nativo do GW2 (`<InputBindings>` / `<action name="..." key="..." mod="..."/>`) mapeando os nomes internos do jogo para os slots do módulo:
    - `WeaponSkill1`..`WeaponSkill5` -> `Weapon1`..`Weapon5`
    - `HealingSkill` -> `Heal`
    - `UtilitySkill1`..`UtilitySkill3` -> `Utility1`..`Utility3`
    - `EliteSkill` -> `Elite`
    - `ProfessionSkill1`..`ProfessionSkill5` -> `Profession1`..`Profession5`
    - `SwapWeapons` -> `WeaponSwap`
    - `Dodge` -> `Dodge`
- **Live Reload (`FileSystemWatcher`):** Monitorar alterações e novos arquivos `.xml` na pasta `InputBinds` para recarregar os atalhos automaticamente sem reiniciar o Blish HUD.
- **Fallback:** Caso nenhum `.xml` exista na pasta, aplicar os binds padrão do GW2 (`1`–`0`, `F1`–`F5`, `` ` ``, `V`) e exibir uma dica na janela de configuração instruindo o usuário a usar *Options > Control Options > Export* no jogo uma única vez.