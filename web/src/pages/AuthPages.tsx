import { useState, type FormEvent, type ReactNode } from 'react';
import { Link } from 'react-router';
import { useAuth } from '../auth/AuthContext';
import { ErrorNotice } from '../components/ErrorNotice';

const MIN_PASSWORD_LENGTH = 12;

export function LoginPage() {
  const { login } = useAuth();
  return (
    <AuthForm
      title="Welcome back"
      subtitle="Log in to see your wallets."
      submitLabel="Log in"
      onSubmit={login}
      footer={
        <>
          New here? <Link to="/register">Create an account</Link>
        </>
      }
    />
  );
}

export function RegisterPage() {
  const { register } = useAuth();
  return (
    <AuthForm
      title="Create your account"
      subtitle="It takes ten seconds. No card needed."
      submitLabel="Create account"
      onSubmit={register}
      passwordHint={`At least ${MIN_PASSWORD_LENGTH} characters. A short sentence is easy to remember and hard to guess.`}
      minPasswordLength={MIN_PASSWORD_LENGTH}
      footer={
        <>
          Already have an account? <Link to="/login">Log in</Link>
        </>
      }
    />
  );
}

interface AuthFormProps {
  title: string;
  subtitle: string;
  submitLabel: string;
  onSubmit: (email: string, password: string) => Promise<void>;
  footer: ReactNode;
  passwordHint?: string;
  minPasswordLength?: number;
}

function AuthForm({ title, subtitle, submitLabel, onSubmit, footer, passwordHint, minPasswordLength }: AuthFormProps) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [submitting, setSubmitting] = useState(false);
  const isRegister = minPasswordLength !== undefined;

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      await onSubmit(email.trim(), password);
    } catch (err) {
      setError(err);
      setSubmitting(false);
    }
  }

  return (
    <main className="auth-page">
      <div className="auth-brand">
        <Logo />
        <span>Vault</span>
      </div>

      <form className="card auth-card" onSubmit={handleSubmit}>
        <h1>{title}</h1>
        <p className="muted">{subtitle}</p>

        <label className="field">
          <span>Email</span>
          <input
            type="email"
            autoComplete="email"
            required
            maxLength={254}
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
        </label>

        <label className="field">
          <span>Password</span>
          <input
            type="password"
            autoComplete={isRegister ? 'new-password' : 'current-password'}
            required
            minLength={minPasswordLength}
            maxLength={128}
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          {passwordHint && <small className="muted">{passwordHint}</small>}
        </label>

        <ErrorNotice error={error} />

        <button className="button button-primary" type="submit" disabled={submitting}>
          {submitting ? 'Please wait…' : submitLabel}
        </button>

        <p className="auth-footer muted">{footer}</p>
      </form>
    </main>
  );
}

export function Logo() {
  return (
    <svg className="logo" viewBox="0 0 32 32" aria-hidden="true">
      <rect width="32" height="32" rx="8" />
      <path d="M9 10l7 13 7-13" />
    </svg>
  );
}
