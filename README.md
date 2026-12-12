<p align="center"><img src="src/Lumo/Assets/lumo.png" width="96" alt="Lumo"></p>

<h1 align="center">Lumo</h1>
<p align="center">Barra flutuante de atalhos para o Windows 11, com o visual do próprio sistema.</p>

<p align="center"><img src="docs/telas/barra.jpg" width="900" alt="Lumo: barra de atalhos no topo da área de trabalho, com uma pasta de jogos aberta"></p>

## Telas

<table>
<tr>
<td width="50%"><img src="docs/telas/aparencia.jpg" alt="Aparência"><br><b>Aparência</b>: tema, cor, transparência, cantos e contorno da barra.</td>
<td width="50%"><img src="docs/telas/linhas.jpg" alt="Linhas"><br><b>Linhas</b>: vários conjuntos de atalhos, trocados pela rodinha do mouse.</td>
</tr>
<tr>
<td width="50%"><img src="docs/telas/atalhos.jpg" alt="Atalhos"><br><b>Atalhos</b>: renomeie, reordene e mova atalhos para outra linha.</td>
<td width="50%"><img src="docs/telas/animacoes.jpg" alt="Animações"><br><b>Animações</b>: ao passar o mouse, ao clicar, ao abrir e ao trocar de linha.</td>
</tr>
</table>

<sub>Imagens com aplicativos e dados fictícios.</sub>

## Como funciona

Arraste aplicativos, arquivos ou pastas para a barra e eles viram atalhos. Clique com o botão direito numa parte vazia da barra para abrir as **Configurações**.

- Atalhos e divisores, reordenados arrastando
- Pastas de aplicativos na barra, com cor e tamanho à sua escolha
- Várias linhas de atalhos, trocadas pela rodinha do mouse, com bolinhas indicadoras (cor, formato e tamanho à sua escolha)
- Design geral para todas as linhas, ou um design próprio por linha
- Temas: Mica, Mica Alt, Acrílico, Vidro, Fosco, Transparente e Sólido
- Cor, transparência, cantos arredondados, tamanho dos ícones e espaçamento
- Largura e altura automáticas (com mínimo) ou fixas
- Posição na tela em %, escolha do monitor, só na área de trabalho ou sempre por cima
- Animações ao passar o mouse, ao clicar, ao abrir e ao trocar de linha
- Abre junto com o Windows e se atualiza sozinho

## Baixar

Baixe o instalador mais novo em **[Releases](../../releases/latest)** (`Lumo-Instalador-X.Y.Z.exe`) e abra.
O Lumo é instalado em Arquivos de Programas, aparece no Menu Iniciar e pode ser removido em Configurações do Windows > Aplicativos.
Se o PC não tiver o .NET 10 Desktop Runtime, o instalador baixa sozinho.

## Notas de atualização

Veja o [CHANGELOG.md](CHANGELOG.md) ou, no Lumo, **Configurações > Sistema > Notas de atualização**.

## Para quem programa

- C# / WPF, .NET 10 com [WPF-UI](https://github.com/lepoco/wpfui) (`src/Lumo`)
- Instalador com NSIS (`installer/lumo.nsi`)
- `./build.sh` gera `publish/Lumo.exe` e `installer/Lumo-Instalador-X.Y.Z.exe` (precisa do .NET SDK 10 e do `makensis`)

Para lançar uma versão: aumente `<Version>` em `src/Lumo/Lumo.csproj`, escreva as notas no `CHANGELOG.md`, rode `./build.sh`, copie o instalador para `updates/` e atualize `updates/latest.json`. Ao enviar para a `main`, o GitHub Actions cria o Release com o instalador.
O app procura a versão nova nos Releases e, se não achar, em `updates/latest.json`.

## Licença

[MIT](LICENSE)
