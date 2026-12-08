// Bir sayfa çizilirken hata olursa ekranın tamamen beyaz kalması yerine açıklama ve yenileme düğmesi gösterir.
import { Component, type ReactNode } from "react";

export default class ErrorBoundary extends Component<{ children: ReactNode; resetKey?: string }, { error: Error | null }> {
  state = { error: null as Error | null };
  static getDerivedStateFromError(error: Error) { return { error }; }
  componentDidUpdate(prev: { resetKey?: string }) {
    if (prev.resetKey !== this.props.resetKey && this.state.error) this.setState({ error: null });
  }
  componentDidCatch(error: Error) { console.error("Sayfa hatası:", error); }
  render() {
    if (!this.state.error) return this.props.children;
    return (
      <div className="card mx-auto max-w-xl space-y-3 p-6 text-sm">
        <h2>Bu sayfa açılırken bir hata oluştu</h2>
        <p className="text-stone-600">Girdiğiniz veriler sunucuda kayıtlıdır. Sayfayı yenileyin; hata sürerse aşağıdaki teknik ayrıntıyı paylaşın.</p>
        <pre className="overflow-x-auto rounded-lg bg-stone-100 p-3 text-xs text-stone-700">{this.state.error.message}</pre>
        <button className="btn-primary" onClick={() => window.location.reload()}>Sayfayı yenile</button>
      </div>
    );
  }
}
