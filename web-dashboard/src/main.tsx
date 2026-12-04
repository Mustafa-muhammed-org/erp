import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './fonts.css'
import './index.css'
import App from './App.tsx'
import ErrorBoundary from './components/common/ErrorBoundary'
import { initializeGlobalNumeralConverter } from './utils/arabicNumeralConverter'
import { initializeGlobalAutofillSuppressor } from './utils/disableAutofill'
import { installGlobalAuthFetchInterceptor } from './lib/api-client'

// Install global HTTP 401 instant lockout / single-flight refresh interceptor
try {
  installGlobalAuthFetchInterceptor();
} catch (e) {
  console.error('Failed to install auth fetch interceptor:', e);
}

// Initialize application-wide numeral conversion (Arabic/Persian -> Western 0-9)
try {
  initializeGlobalNumeralConverter();
} catch (e) {
  console.error('Failed to initialize numeral converter:', e);
}

// Initialize application-wide autofill and suggestion suppression (Safari/Chrome/Edge)
try {
  initializeGlobalAutofillSuppressor();
} catch (e) {
  console.error('Failed to initialize autofill suppressor:', e);
}

// Intercept Cmd+Shift+R / Ctrl+Shift+R to prevent Safari from entering Reader Mode ("نمط القارئ")
// and instead execute a standard page reload.
window.addEventListener(
  'keydown',
  (e: KeyboardEvent) => {
    if ((e.metaKey || e.ctrlKey) && e.shiftKey && (e.key === 'r' || e.key === 'R' || e.code === 'KeyR')) {
      e.preventDefault();
      e.stopPropagation();
      window.location.reload();
    }
  },
  true
);

// Auto-reload cleanly when a newly deployed build invalidates old lazy-loaded JS chunks
window.addEventListener('vite:preloadError', (event) => {
  event.preventDefault();
  try {
    const lastReloadRaw = sessionStorage.getItem('zilox_preload_reload_at');
    const lastReloadAt = lastReloadRaw ? Number(lastReloadRaw) : 0;
    const now = Date.now();
    if (!Number.isFinite(lastReloadAt) || now - lastReloadAt > 10_000) {
      sessionStorage.setItem('zilox_preload_reload_at', String(now));
      window.location.reload();
    }
  } catch {
    window.location.reload();
  }
});

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <App />
    </ErrorBoundary>
  </StrictMode>,
)
