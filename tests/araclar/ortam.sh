# Ortak ortam değişkenleri: source tests/araclar/ortam.sh
export DOTNET_ROOT=/home/claude/dotnet PATH=/home/claude/dotnet:$PATH NO_PROXY='*' no_proxy='*'
export DEPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export PANEL="$(dirname "$DEPO")/muhendisliktasarimiyonetimpaneli-233311076"
