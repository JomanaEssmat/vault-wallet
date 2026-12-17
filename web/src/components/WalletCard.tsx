import { useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, newIdempotencyKey, type LedgerEntry, type Wallet } from '../api/client';
import { ApiError } from '../api/errors';
import { ErrorNotice } from './ErrorNotice';
import { formatMoney, formatTime } from './format';

export const WALLETS_KEY = ['wallets'] as const;
const historyKey = (walletId: string) => ['history', walletId] as const;

/**
 * Network blips are retried automatically, which is only safe because every attempt of one
 * user action carries the same Idempotency-Key. 4xx answers are final and never retried.
 */
const retryMoneyRequest = (failures: number, error: unknown) =>
  failures < 2 && !(error instanceof ApiError && error.status < 500);

type Panel = 'deposit' | 'send' | 'activity';

export function WalletCard({ wallet }: { wallet: Wallet }) {
  const [panel, setPanel] = useState<Panel>('deposit');

  return (
    <article className="card wallet-card">
      <div className="wallet-head">
        <span className="currency-badge">{wallet.currency}</span>
        <span className="muted small">Updated {formatTime(wallet.updatedAt)}</span>
      </div>

      <p className="balance" aria-label={`${wallet.currency} balance`}>
        {formatMoney(wallet.balance, wallet.currency)}
      </p>

      <div className="tabs" role="tablist">
        {(['deposit', 'send', 'activity'] as const).map((p) => (
          <button
            key={p}
            role="tab"
            aria-selected={panel === p}
            className={panel === p ? 'tab tab-active' : 'tab'}
            onClick={() => setPanel(p)}
          >
            {p === 'deposit' ? 'Deposit' : p === 'send' ? 'Send' : 'Activity'}
          </button>
        ))}
      </div>

      {panel === 'deposit' && <DepositForm wallet={wallet} />}
      {panel === 'send' && <SendForm wallet={wallet} />}
      {panel === 'activity' && <Activity wallet={wallet} />}
    </article>
  );
}

function DepositForm({ wallet }: { wallet: Wallet }) {
  const queryClient = useQueryClient();
  const [amount, setAmount] = useState('');

  const deposit = useMutation({
    mutationFn: ({ value, key }: { value: number; key: string }) => api.deposit(wallet.id, value, key),
    retry: retryMoneyRequest,
    onSuccess: (updated) => {
      // Write the server's answer straight into the cache: no refetch, no flicker.
      queryClient.setQueryData<Wallet[]>(WALLETS_KEY, (list) => list?.map((w) => (w.id === updated.id ? updated : w)));
      void queryClient.invalidateQueries({ queryKey: historyKey(wallet.id) });
      setAmount('');
    },
  });

  function handleSubmit(event: FormEvent) {
    event.preventDefault();
    deposit.mutate({ value: Number(amount), key: newIdempotencyKey() });
  }

  return (
    <form className="panel" onSubmit={handleSubmit}>
      <div className="inline-form">
        <label className="sr-only" htmlFor={`amount-${wallet.id}`}>
          Amount to deposit
        </label>
        <AmountInput id={`amount-${wallet.id}`} value={amount} onChange={setAmount} />
        <button className="button button-primary" type="submit" disabled={deposit.isPending}>
          {deposit.isPending ? 'Depositing…' : 'Deposit'}
        </button>
      </div>
      <ErrorNotice error={deposit.error} />
    </form>
  );
}

function SendForm({ wallet }: { wallet: Wallet }) {
  const queryClient = useQueryClient();
  const [to, setTo] = useState('');
  const [amount, setAmount] = useState('');
  const [note, setNote] = useState('');
  const [sentTo, setSentTo] = useState<string | null>(null);

  // Everything the request needs is captured at click time and passed as variables, so an
  // automatic retry sends exactly the same request (same key, same body) even if the user keeps typing.
  const send = useMutation({
    mutationFn: (v: { to: string; amount: number; note: string; key: string }) =>
      api.transfer(wallet.id, v.to, v.amount, v.note, v.key),
    retry: retryMoneyRequest,
    onSuccess: (result) => {
      queryClient.setQueryData<Wallet[]>(WALLETS_KEY, (list) =>
        list?.map((w) => (w.id === result.fromWalletId ? { ...w, balance: result.balanceAfter, updatedAt: result.createdAt } : w)),
      );
      void queryClient.invalidateQueries({ queryKey: historyKey(wallet.id) });
      setSentTo(`${formatMoney(result.amount, result.currency)} sent to ${result.recipientEmail}`);
      setAmount('');
      setNote('');
    },
  });

  function handleSubmit(event: FormEvent) {
    event.preventDefault();
    setSentTo(null);
    send.mutate({ to: to.trim(), amount: Number(amount), note: note.trim(), key: newIdempotencyKey() });
  }

  return (
    <form className="panel" onSubmit={handleSubmit}>
      <label className="field">
        <span>Recipient email</span>
        <input type="email" required maxLength={254} value={to} onChange={(e) => setTo(e.target.value)} />
      </label>
      <div className="inline-form">
        <label className="sr-only" htmlFor={`send-${wallet.id}`}>
          Amount to send
        </label>
        <AmountInput id={`send-${wallet.id}`} value={amount} onChange={setAmount} max={wallet.balance} />
        <input
          aria-label="Note (optional)"
          placeholder="Note (optional)"
          maxLength={140}
          value={note}
          onChange={(e) => setNote(e.target.value)}
        />
      </div>
      <button className="button button-primary" type="submit" disabled={send.isPending || wallet.balance <= 0}>
        {send.isPending ? 'Sending…' : `Send ${wallet.currency}`}
      </button>
      {sentTo && (
        <div className="notice notice-success" role="status">
          {sentTo}
        </div>
      )}
      <ErrorNotice error={send.error} />
    </form>
  );
}

function Activity({ wallet }: { wallet: Wallet }) {
  const history = useQuery({ queryKey: historyKey(wallet.id), queryFn: () => api.history(wallet.id) });

  if (history.isPending) return <p className="muted small panel">Loading…</p>;
  if (history.isError) return <ErrorNotice error={history.error} />;
  if (history.data.length === 0) return <p className="muted small panel">No activity yet.</p>;

  return (
    <ul className="activity panel">
      {history.data.map((entry) => (
        <li key={entry.id}>
          <div>
            <span className="activity-title">{describe(entry)}</span>
            <span className="muted small">
              {formatTime(entry.createdAt)}
              {entry.note && ` · ${entry.note}`}
            </span>
          </div>
          <span className={entry.amount < 0 ? 'amount-out' : 'amount-in'}>
            {entry.amount > 0 && '+'}
            {formatMoney(entry.amount, wallet.currency)}
          </span>
        </li>
      ))}
    </ul>
  );
}

function describe(entry: LedgerEntry): string {
  switch (entry.type) {
    case 'deposit':
      return 'Deposit';
    case 'transfer_in':
      return `From ${entry.counterparty}`;
    case 'transfer_out':
      return `To ${entry.counterparty}`;
    case 'opening_balance':
      return 'Opening balance';
  }
}

function AmountInput({ id, value, onChange, max = 1_000_000 }: { id: string; value: string; onChange: (v: string) => void; max?: number }) {
  return (
    <input
      id={id}
      type="number"
      inputMode="decimal"
      min="0.01"
      max={max}
      step="0.01"
      placeholder="Amount"
      required
      value={value}
      onChange={(e) => onChange(e.target.value)}
    />
  );
}
