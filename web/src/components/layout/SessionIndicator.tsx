import { useEffect, useRef, useState, type FormEvent } from 'react';
import { ChevronDown, KeyRound, Loader2, LogIn, LogOut, ShieldCheck, UserRound } from 'lucide-react';
import { session, useSession, type Role } from '../../auth/session';

const ROLE_META: Record<Role, { label: string; description: string; icon: typeof ShieldCheck; tone: string }> = {
  Admin: {
    label: 'Admin',
    description: 'Tüm iş akışlarını yönetir ve sağlayıcı API anahtarlarını değiştirir.',
    icon: ShieldCheck,
    tone: 'text-amber-300 ring-amber-400/40 bg-amber-400/10',
  },
  Operator: {
    label: 'Operator',
    description: 'İş akışı başlatır; yalnızca kendi akışlarını onaylar veya iptal eder.',
    icon: UserRound,
    tone: 'text-sky-300 ring-sky-400/40 bg-sky-400/10',
  },
};

const METHOD_LABEL: Record<string, string> = { demo: 'Demo oturumu', jwt: 'Erişim tokenı', api_key: 'API anahtarı' };

function remaining(expiresAt: number | null): string {
  if (expiresAt === null) {
    return 'süresiz';
  }
  const minutes = Math.max(0, Math.round((expiresAt - Date.now()) / 60_000));
  return minutes >= 60
    ? `${String(Math.floor(minutes / 60))} sa ${String(minutes % 60)} dk kaldı`
    : `${String(minutes)} dk kaldı`;
}

/** Top-bar session pill: who is signed in, with which role, and one-click demo sign-in or role switch. */
export function SessionIndicator() {
  const auth = useSession();
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pasted, setPasted] = useState('');
  const rootRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) {
      return;
    }
    const onPointer = (event: PointerEvent): void => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) {
        setOpen(false);
      }
    };
    const onKey = (event: KeyboardEvent): void => {
      if (event.key === 'Escape') {
        setOpen(false);
      }
    };
    document.addEventListener('pointerdown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('pointerdown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const run = async (action: () => Promise<void>): Promise<void> => {
    setBusy(true);
    setError(null);
    try {
      await action();
      setPasted('');
      setOpen(false);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'İşlem başarısız oldu.');
    } finally {
      setBusy(false);
    }
  };

  const submitToken = (event: FormEvent): void => {
    event.preventDefault();
    void run(() => session.signInWithToken(pasted));
  };

  if (auth.status === 'loading') {
    return (
      <span
        className="inline-flex h-8 shrink-0 items-center gap-1.5 rounded-lg px-2.5 text-xs text-slate-500 ring-1 ring-inset ring-surface-600"
        title={auth.error ?? undefined}
      >
        <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden />
        {auth.error ? 'API bekleniyor…' : 'Oturum açılıyor…'}
      </span>
    );
  }

  const user = auth.user;
  const meta = user ? ROLE_META[user.role] : null;
  const RoleIcon = meta?.icon ?? LogIn;

  return (
    <div ref={rootRef} className="relative shrink-0">
      <button
        type="button"
        onClick={() => {
          setOpen((o) => !o);
        }}
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-label={user ? `Oturum: ${user.name} (${user.role})` : 'Oturum aç'}
        className={`inline-flex h-8 items-center gap-1.5 rounded-lg pl-2 pr-1.5 text-xs font-medium ring-1 ring-inset transition-colors ${
          user && meta
            ? 'bg-surface-950 text-slate-200 ring-surface-600 hover:ring-surface-500'
            : 'bg-sky-500/10 text-sky-200 ring-sky-400/40 hover:bg-sky-500/20'
        }`}
      >
        <RoleIcon className={`h-3.5 w-3.5 ${meta ? meta.tone.split(' ')[0] : ''}`} aria-hidden />
        {user && meta ? (
          <>
            <span className="max-w-[110px] truncate">{user.name}</span>
            <span className={`rounded px-1 py-px font-mono text-[10px] ring-1 ring-inset ${meta.tone}`}>{meta.label}</span>
          </>
        ) : (
          <span>Oturum aç</span>
        )}
        <ChevronDown className={`h-3.5 w-3.5 text-slate-500 transition-transform ${open ? 'rotate-180' : ''}`} aria-hidden />
      </button>

      {open && (
        <div
          role="dialog"
          aria-label="Oturum"
          className="absolute right-0 top-10 z-50 w-80 animate-fade-in rounded-xl border border-surface-600 bg-surface-900 p-4 text-sm shadow-2xl shadow-black/50"
        >
          {user && meta ? (
            <div className="space-y-3">
              <div className="flex items-start justify-between gap-3">
                <div className="min-w-0">
                  <div className="truncate font-semibold text-slate-100">{user.name}</div>
                  <div className="truncate font-mono text-[11px] text-slate-500">{user.id}</div>
                </div>
                <span className={`shrink-0 rounded-md px-1.5 py-0.5 font-mono text-[11px] ring-1 ring-inset ${meta.tone}`}>
                  {meta.label}
                </span>
              </div>
              <p className="text-xs leading-relaxed text-slate-400">{meta.description}</p>
              <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 font-mono text-[11px]">
                <dt className="text-slate-500">yöntem</dt>
                <dd className="text-slate-300">{METHOD_LABEL[user.authMethod] ?? user.authMethod}</dd>
                <dt className="text-slate-500">süre</dt>
                <dd className="text-slate-300">{remaining(auth.expiresAt)}</dd>
              </dl>
            </div>
          ) : (
            <p className="text-xs leading-relaxed text-slate-400">
              API, iş akışlarını başlatmak ve izlemek için oturum ister.{' '}
              {auth.demoEnabled ? 'Demo modunda tek tıkla oturum açabilirsiniz.' : ''}
            </p>
          )}

          {auth.demoEnabled && (
            <div className="mt-4">
              <div className="mb-1.5 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
                {user ? 'Demo rolü değiştir' : 'Demo oturumu'}
              </div>
              <div className="grid grid-cols-2 gap-2">
                {(['Operator', 'Admin'] as const).map((role) => {
                  const RoleOption = ROLE_META[role].icon;
                  const active = user?.role === role && user.authMethod === 'demo';
                  return (
                    <button
                      key={role}
                      type="button"
                      disabled={busy || active}
                      onClick={() => void run(() => session.signInDemo(role))}
                      className={`inline-flex items-center justify-center gap-1.5 rounded-lg px-2 py-1.5 text-xs font-medium ring-1 ring-inset disabled:cursor-default ${
                        active ? ROLE_META[role].tone : 'text-slate-300 ring-surface-600 hover:bg-surface-800'
                      }`}
                    >
                      {busy && !active ? (
                        <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden />
                      ) : (
                        <RoleOption className="h-3.5 w-3.5" aria-hidden />
                      )}
                      {role}
                    </button>
                  );
                })}
              </div>
            </div>
          )}

          {!user && (
            <form onSubmit={submitToken} className="mt-4 space-y-2">
              <label htmlFor="session-token" className="block text-[11px] font-semibold uppercase tracking-wide text-slate-500">
                Erişim tokenı
              </label>
              <div className="flex gap-2">
                <input
                  id="session-token"
                  value={pasted}
                  onChange={(e) => {
                    setPasted(e.target.value);
                  }}
                  placeholder="eyJhbGciOi…"
                  autoComplete="off"
                  className="h-8 min-w-0 flex-1 rounded-lg border border-surface-600 bg-surface-950 px-2 font-mono text-xs text-slate-200 placeholder:text-slate-600 focus:border-sky-500/60 focus:outline-none"
                />
                <button
                  type="submit"
                  disabled={busy || pasted.trim().length < 20}
                  className="inline-flex h-8 items-center gap-1 rounded-lg px-2.5 text-xs font-medium text-slate-200 ring-1 ring-inset ring-surface-600 hover:bg-surface-800 disabled:text-slate-600"
                >
                  <KeyRound className="h-3.5 w-3.5" aria-hidden />
                  Giriş
                </button>
              </div>
            </form>
          )}

          {(error ?? auth.error) && <p className="mt-3 text-xs text-rose-300">{error ?? auth.error}</p>}

          {user && (
            <button
              type="button"
              onClick={() => {
                session.signOut();
                setOpen(false);
              }}
              className="mt-4 inline-flex w-full items-center justify-center gap-1.5 rounded-lg px-2 py-1.5 text-xs font-medium text-rose-300 ring-1 ring-inset ring-rose-500/30 hover:bg-rose-500/10"
            >
              <LogOut className="h-3.5 w-3.5" aria-hidden />
              Oturumu kapat
            </button>
          )}
        </div>
      )}
    </div>
  );
}
