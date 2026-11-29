import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    @if (auth.user()) {
      <div class="app-shell">
        <aside class="sidebar">
          <a class="brand" routerLink="/">
            <span class="brand-mark">P</span>
            <span><strong>PicoChain</strong><small>Logistics intelligence</small></span>
          </a>
          <nav aria-label="Main navigation">
            <p class="nav-label">Workspace</p>
            <a routerLink="/" [routerLinkActiveOptions]="{ exact: true }" routerLinkActive="active">Dashboard</a>
            <a routerLink="/shipments" routerLinkActive="active">Shipments</a>
            <a routerLink="/orders" routerLinkActive="active">Orders</a>
            <a routerLink="/approvals" routerLinkActive="active">Approval Center</a>
            <a routerLink="/ai-copilot" routerLinkActive="active">AI Copilot</a>
            @if (auth.user()?.role === 'Manager') {
              <a routerLink="/integration-studio" routerLinkActive="active">Integration Studio</a>
            }
            <p class="nav-label">Intelligence</p>
            <a routerLink="/agent-control" routerLinkActive="active">Agent Control</a>
            <a routerLink="/evaluations" routerLinkActive="active">Evaluations</a>
            <a routerLink="/observability" routerLinkActive="active">Monitoring</a>
            <a routerLink="/audit" routerLinkActive="active">Audit Trail</a>
          </nav>
          <div class="sidebar-footer"><span class="status-dot"></span><span>Platform online</span></div>
        </aside>
        <section class="workspace">
          <header class="topbar">
            <span class="eyebrow">PicoChain <span aria-hidden="true">/</span> Operations workspace</span>
            <div class="user-menu">
              <span>{{ auth.user()?.name }}</span>
              <span class="user-role">{{ auth.user()?.role }}</span>
              <button type="button" (click)="logout()">Sign out</button>
            </div>
          </header>
          <main class="content"><router-outlet /></main>
        </section>
      </div>
    } @else {
      <router-outlet />
    }
  `,
})
export class AppComponent {
  readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }
}
