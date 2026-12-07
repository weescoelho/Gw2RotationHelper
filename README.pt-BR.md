# GW2 Rotation Helper

🇬🇧 [English](README.md) · 🇧🇷 Português

Um assistente de rotação no estilo Hekili para Guild Wars 2, feito como módulo do [Blish HUD](https://blishhud.com).

Você escreve a sequência de skills de cada linha da sua rotação (como aparece nos guias da comunidade) e o módulo mostra, na tela, qual tecla apertar agora e as próximas. Ele avança a fila conforme você aperta as teclas, usando os seus próprios keybinds.

![Overlay mostrando a skill atual e as próximas](docs/images/overlay.png)

## O que ele faz

- **Fila na tela:** mostra o passo atual em destaque, com ícone e tecla, e os próximos. Pode ser arrastado e travado.
- **Aviso de troca:** quando as próximas skills estão em outra arma, kit ou shroud, um passo laranja manda trocar, e o topo avisa um passo antes.
- **Rotação por linhas:** cada linha tem um rótulo e uma sequência, por exemplo `Spear 3 > 2 > 5`. As linhas são tocadas de cima para baixo e recomeçam ao fim.
- **Openers:** desmarque *Loop* numa linha para ela tocar só no início.
- **Teclas dos seus binds:** o módulo lê o arquivo de keybinds que o próprio GW2 exporta. Funciona em qualquer idioma do cliente, inclusive botões do mouse e combinações como `Ctrl+R`.
- **Colar do guia:** o botão *Paste from guide* converte o texto de um guia em linhas. Títulos como `Shroud Combo` viram rótulos.
- **Ajuste manual:** se um passo estiver com a tecla errada, clique nele e escolha o slot. A escolha vale para todas as ocorrências daquele passo no perfil.
- **Reset automático:** fora de combate, a rotação volta ao início depois de alguns segundos.

![Editor de rotação](docs/images/editor.png)

## Como escrever uma rotação

Escreva um passo por posição da barra, na ordem em que você aperta:

| Escrita | Significa |
|---|---|
| `Spear 3 > 2 > 5` | Arma Spear, skills 3, 2 e 5 |
| `Flamethrower 2 > 3 > 5 > 4` | Equipa o kit Flamethrower (se ainda não estiver equipado) e depois as skills 2, 3, 5 e 4 |
| `Shroud 3 > 2 > Exit Shroud` | Entra no Shroud, usa as skills 3 e 2 e sai |
| `Flux State > Evolve (F5)` | Nomes de skill; `(F5)` diz a tecla direto |
| `Demolish/Shred` | Qualquer uma das duas opções avança a fila |
| `F2`, `U1`, `Heal`, `Elite`, `Swap`, `Dodge` | Slots pelo nome |

Um passo sem tecla conhecida aparece em vermelho no editor e não trava a fila: o módulo pula por ele quando você aperta a tecla do passo seguinte.

## Instalação

1. Tenha o [Blish HUD](https://blishhud.com) instalado (versão 1.2.0 ou superior).
2. Baixe o arquivo `Gw2RotationHelper.bhm`.
3. Coloque-o na pasta de módulos do Blish HUD. Por padrão:
   `Documentos\Guild Wars 2\addons\blishhud\modules\`
4. Abra ou reinicie o Blish HUD e ative o módulo em *Modules*.

### Keybinds do jogo

Para o módulo usar as suas teclas, exporte os binds uma vez no jogo:

*Options > Control Options > Export*

O arquivo é salvo em `Documentos\Guild Wars 2\InputBinds\`. O módulo o lê automaticamente e recarrega quando ele muda. Se nenhum arquivo for encontrado, ele usa os binds padrão do GW2 e avisa no editor.

## Uso

- **Clique no ícone do módulo** (canto da tela) para abrir o editor.
- **Clique com o botão direito** no mesmo ícone para o menu: mostrar/esconder o overlay, travar, reiniciar a rotação.
- **Tamanho do overlay:** nas configurações do Blish HUD, *Overlay size (%)* vai de 50 a 150. Abaixo de 70% o overlay fica compacto: ícone com a tecla embaixo, sem o nome da skill (passe o mouse para ver).
- **Opacidade e tamanho da fila:** *Opacity (%)* controla o fundo da caixa, de 0 a 100 (ícones e teclas continuam sólidos); *Next skills* mostra de 1 a 8 próximas skills.
- Nas configurações do Blish HUD você pode definir uma tecla para reiniciar a rotação e outra para pular um passo, caso perca o sincronismo.

## Privacidade e termos

O módulo só lê o arquivo de keybinds exportado e o estado de combate do personagem pelo MumbleLink, que o próprio Blish HUD disponibiliza. Ele não envia teclas ao jogo, não lê memória e não automatiza nada: apenas mostra na tela o que a sua rotação pede.

Os ícones e nomes de skill vêm da [API pública do GW2](https://wiki.guildwars2.com/wiki/API:Main) e ficam em cache local.

## Desenvolvimento

Requer o .NET SDK 8 e o projeto compila com `net48`.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1
```

O script roda os testes de lógica (`tests/`: parser, fila e leitura de keybinds), compila, empacota o `.bhm` em `dist\` e copia para a pasta de módulos do Blish HUD. Ele precisa que o Blish HUD esteja fechado ou com o módulo desativado, porque o arquivo fica travado enquanto está em uso.

Para rodar só os testes: `dotnet run --project tests`.

## Licença

A definir.
