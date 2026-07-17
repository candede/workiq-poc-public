import type { FormEvent } from "react";
import { useState } from "react";
import { ArrowRight, Layers3, ShieldCheck } from "lucide-react";
import { AppFooter } from "./AppFooter";

type LoginViewProps = {
  onLogin: (email: string) => Promise<void>;
  error: string | null;
  lastEmail: string;
};

export function LoginView({ onLogin, error, lastEmail }: LoginViewProps) {
  const [email, setEmail] = useState(lastEmail);
  const [isSubmitting, setIsSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setIsSubmitting(true);

    try {
      await onLogin(email.trim());
    } finally {
      setIsSubmitting(false);
    }
  }

  return (
    <main className="login-shell">
      <section className="login-brand-panel" aria-label="WorkIQ">
        <div className="login-brand-lockup">
          <span className="brand-mark" aria-hidden="true">
            <Layers3 size={22} strokeWidth={1.8} />
          </span>
          <span className="brand-copy">
            <strong>WorkIQ</strong>
            <small>Agent workspace</small>
          </span>
        </div>
        <div className="login-statement">
          <p className="eyebrow">Organizational intelligence</p>
          <h1>Make work knowledge useful.</h1>
          <p>
            A focused space to ask, investigate, and move through the work that
            matters.
          </p>
        </div>
        <div className="login-trust-line">
          <ShieldCheck size={17} strokeWidth={1.8} aria-hidden="true" />
          <span>Secure tenant authentication</span>
        </div>
        <AppFooter />
      </section>

      <form className="login-panel" onSubmit={handleSubmit}>
        <div className="login-form-heading">
          <p className="eyebrow">Welcome back</p>
          <h2>Open your workspace</h2>
          <p>Use your organization account to continue.</p>
        </div>

        <label className="field">
          <span>Email</span>
          <input
            type="email"
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            placeholder="name@company.com"
            autoComplete="email"
            required
          />
        </label>

        {error ? <p className="error-text">{error}</p> : null}

        <button type="submit" disabled={isSubmitting}>
          {isSubmitting ? "Signing in" : "Continue"}
          {!isSubmitting ? (
            <ArrowRight size={17} strokeWidth={2} aria-hidden="true" />
          ) : null}
        </button>
      </form>
    </main>
  );
}
