import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService, CurrentUser } from '../../core/auth.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FormsModule],
  template: `
    <main class="login-page">
      <div class="login-layout">
        <section class="login-intro" aria-label="PicoChain logistics intelligence">
          <div class="login-intro-brand">
            <span class="brand-mark">P</span>
            <span><strong>PicoChain</strong><small>Logistics intelligence</small></span>
          </div>
          <div class="login-intro-copy">
            <span class="login-intro-kicker">Operations, with clarity</span>
            <h2>A clearer view of every move.</h2>
            <p>Coordinate orders, monitor shipments, and keep intelligent workflows moving from one connected workspace.</p>
          </div>
          <div class="login-status"><span class="status-dot"></span><span>Logistics workspace ready</span></div>
        </section>
        <section class="login-card" aria-labelledby="login-title">
          <span class="login-card-eyebrow">Operations workspace</span>
          <h1 id="login-title">Welcome to PicoChain</h1>
          <p>Sign in to continue to your logistics workspace.</p>
          @if (error()) {<p class="error" role="alert">{{ error() }}</p>}
          <form (ngSubmit)="login()">
            <label for="login-name">Name</label>
            <input id="login-name" name="name" [(ngModel)]="name" autocomplete="name" placeholder="Your name">
            <label for="login-role">Workspace role</label>
            <select id="login-role" name="role" [(ngModel)]="role">
              <option value="Operator">Operator</option>
              <option value="Manager">Manager</option>
            </select>
            <button type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Enter workspace' }}</button>
          </form>
          <small>Development authentication is enabled for local demonstration.</small>
        </section>
      </div>
    </main>
  `,
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  name = '';
  role: CurrentUser['role'] = 'Operator';
  readonly busy = signal(false);
  readonly error = signal('');

  async login(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.auth.login(this.name, this.role);
      await this.router.navigateByUrl('/');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Sign-in failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
