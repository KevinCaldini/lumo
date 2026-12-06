# Lumo

Barra flutuante de atalhos para o Windows 11, com visual integrado ao sistema.

- Atalhos e divisores (arrastar e soltar, reordenar arrastando)
- Várias linhas de atalhos, trocadas pela rodinha do mouse (bolinhas indicadoras à esquerda)
- Design geral + design próprio por linha (herda o geral até ser editado)
- Temas: Mica, Mica Alt, Acrílico, Vidro, Fosco, Transparente, Sólido
- Cor, transparência, arredondamento, tamanho dos ícones, espaçamento, largura/altura fixa ou automática
- Posição na tela em %, monitor, "só no desktop" ou "sempre por cima"
- Animações ao passar o mouse e ao clicar, com intensidade e velocidade
- Iniciar com o Windows, ícone na bandeja
- Atualização pelo próprio app (Configurações → Sistema), a partir dos Releases deste repositório

## Estrutura

- `src/Lumo` — app WPF (.NET 10, WPF-UI)
- `installer/lumo.nsi` — instalador NSIS (Arquivos de Programas, Menu Iniciar, desinstalador)
- `build.sh` — compila o app e gera o instalador

## Publicar uma versão nova

1. Aumente `<Version>` em `src/Lumo/Lumo.csproj` e `VERSION` em `installer/lumo.nsi`.
2. Rode `./build.sh`.
3. Copie `installer/Lumo-Instalador.exe` para `updates/Lumo-Instalador-X.Y.Z.exe` e atualize `updates/latest.json` (version, file, notes).
4. Faça commit e push na `main`.

O botão "Verificar atualizações" lê `updates/latest.json` pela API do GitHub usando a chave de acesso (fine-grained token, somente leitura de Contents deste repositório), que fica salva no PC criptografada com DPAPI.
