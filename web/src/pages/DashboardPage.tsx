import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, type Wallet } from '../api/client';
import { useAuth } from '../auth/AuthContext';
import { ErrorNotice } from '../components/ErrorNotice';
import { WALLETS_KEY, WalletCard } from '../components/WalletCard';
import { Logo } from './AuthPages';

// Must match the API's allow-list (Vault.Domain.Wallets.Currencies).
const CURRENCIES = ['USD', 'EUR', 'GBP', 'EGP', 'SAR', 'AED'] as const;

export function DashboardPage() {
  const { state, logout } = useAuth();
  const wallets = useQuery({ queryKey: WALLETS_KEY, queryFn: api.listWallets });
  const email = state.status === 'authenticated' ? state.user.email : '';

  return (
    <div className="app">
      <header className="topbar">
        <div className="brand">
          <Logo />
          <span>Vault</span>
        </div>
        <div className="topbar-user">
          <span className="muted">{email}</span>
          <button className="button button-ghost" onClick={() => void logout()}>
            Log out
          </button>
        </div>
      </header>

      <main className="content">
        <div className="page-heading">
          <h1>Your wallets</h1>
          <p className="muted">Deposit, send money to anyone with a Vault account, and see every movement.</p>
        </div>

        {wallets.isPending && <WalletSkeleton />}
        {wallets.isError && <ErrorNotice error={wallets.error} />}

        {wallets.data && (
          <section className="wallet-grid">
            {wallets.data.map((wallet) => (
              <WalletCard key={wallet.id} wallet={wallet} />
            ))}
            <OpenWalletCard existing={wallets.data.map((w) => w.currency)} />
          </section>
        )}
      </main>
    </div>
  );
}

function OpenWalletCard({ existing }: { existing: string[] }) {
  const queryClient = useQueryClient();
  const available = CURRENCIES.filter((c) => !existing.includes(c));
  const [currency, setCurrency] = useState<string>('');
  const selected = available.includes(currency as (typeof CURRENCIES)[number]) ? currency : (available[0] ?? '');

  const open = useMutation({
    mutationFn: api.openWallet,
    onSuccess: (wallet) => queryClient.setQueryData<Wallet[]>(WALLETS_KEY, (list) => [...(list ?? []), wallet]),
  });

  if (available.length === 0) return null;

  return (
    <article className="card wallet-card wallet-card-new">
      <h2>Open a wallet</h2>
      <p className="muted small">Hold money in another currency.</p>
      <form
        className="inline-form"
        onSubmit={(e) => {
          e.preventDefault();
          open.mutate(selected);
        }}
      >
        <label className="sr-only" htmlFor="new-wallet-currency">
          Currency
        </label>
        <select id="new-wallet-currency" value={selected} onChange={(e) => setCurrency(e.target.value)}>
          {available.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>
        <button className="button button-secondary" type="submit" disabled={open.isPending}>
          {open.isPending ? 'Opening…' : 'Open'}
        </button>
      </form>
      <ErrorNotice error={open.error} />
    </article>
  );
}

function WalletSkeleton() {
  return (
    <section className="wallet-grid" aria-busy="true" aria-label="Loading wallets">
      {[0, 1].map((i) => (
        <div key={i} className="card wallet-card skeleton" />
      ))}
    </section>
  );
}
