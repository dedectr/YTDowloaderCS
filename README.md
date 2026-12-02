# BaixarMusic

Baixar áudio e vídeo do YouTube com uma CLI bonita em .NET e um painel web local.

- CLI com barra de progresso, escolha de formato e pasta de saída.
- Painel web responsivo com preview do vídeo, fila de downloads e biblioteca para reproduzir os arquivos.
- O painel roda **só com `python -m http.server`** (modo estático) ou com o backend .NET (download pelo navegador).
- `ffmpeg` é opcional: quando instalado, o vídeo é baixado na melhor qualidade e o áudio é juntado automaticamente.

## Requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download) para a CLI/backend.
- [Python 3](https://www.python.org/) apenas para servir o painel estático.
- `ffmpeg` (opcional, recomendado) para vídeos na melhor qualidade.

## Painel web

### Modo estático (só Python)

Na raiz do projeto:

```bash
python -m http.server 8000
```

Abra <http://localhost:8000/> (o `index.html` da raiz redireciona para o painel) ou vá direto em <http://localhost:8000/web/>.

Nesse modo o painel funciona sem backend: você pode ver a fila (se o backend estiver ligado), navegar na biblioteca, reproduzir arquivos já baixados e copiar o comando de download para colar no terminal.

> Se o backend estiver em outra porta, abra o painel com `?api=PORTA`. Exemplo: <http://localhost:8000/web/?api=5099>.

### Modo completo (painel + API + downloads pelo navegador)

```bash
dotnet run --project src -- serve
```

Abra <http://localhost:5080/>. Nesse modo o painel também é servido pelo próprio .NET, e o botão **Baixar agora** envia o link direto para a API.

Opções úteis:

```bash
dotnet run --project src -- serve --port 5099   # outra porta
dotnet run --project src -- serve --open        # abre o navegador
```

> Você também pode rodar o painel com `python -m http.server` e o backend em outro terminal. O painel detecta a API em `http://localhost:5080` sozinho.

## CLI

```bash
# Áudio (padrão)
dotnet run --project src -- "https://www.youtube.com/watch?v=..."

# Vídeo
dotnet run --project src -- "https://www.youtube.com/watch?v=..." --video

# Escolher pasta de saída
dotnet run --project src -- "https://youtu.be/..." --audio --out ./meus-audios

# Ajuda
dotnet run --project src -- --help
```

Sem argumentos, a CLI pergunta a URL e o formato de forma interativa.

Os arquivos são salvos em:

```text
downloads/
├── audio/
└── video/
```

## API (usada pelo painel)

| Método | Rota | Descrição |
| --- | --- | --- |
| `GET` | `/api/health` | Status do backend e disponibilidade do ffmpeg |
| `POST` | `/api/download` | Cria um download: `{ "url": "...", "kind": "audio" \| "video" }` |
| `GET` | `/api/jobs` | Lista os downloads recentes |
| `GET` | `/api/jobs/{id}` | Status de um download |
| `GET` | `/api/library` | Lista os arquivos baixados |
| `GET` | `/media/{audio\|video}/{arquivo}` | Serve o arquivo (com suporte a Range) |

## Estrutura

```text
src/
├── Api/ApiServer.cs          # API HTTP + arquivos estáticos
├── Cli/                      # comandos, opções e saída no terminal
├── Infra/Downloader/         # YoutubeExplode, ffmpeg e nomes de arquivo
└── Interfaces/IDownloader.cs
web/
├── index.html
├── styles.css
├── app.js
└── favicon.svg
```

## Observações

- O modo vídeo tenta baixar o melhor stream de vídeo e o melhor de áudio. Se o `ffmpeg` não estiver disponível, usa o stream combinado (geralmente até 720p).
- Os nomes dos arquivos são limpos e não sobrescrevem downloads existentes.
- Baixe apenas conteúdo que você tem direito de baixar.
