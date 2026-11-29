import { DatePipe } from '@angular/common';
import { Component, DestroyRef, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiClientService } from '../../core/api-client.service';
import { RealtimeService } from '../../core/realtime.service';

type Shipment = { id: string; status: string };
type Order = { id: string; status: string };
type Approval = { approvalRequestId: string };
type AgentTask = { id: string; agentName: string; status: string; createdAt: string; correlationId?: string };

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    <main>
      <header class="page-heading">
        <div>
          <span class="page-kicker">Operations overview</span>
          <h1>Good to see you</h1>
          <p>Monitor logistics activity and coordinate your team's next move.</p>
        </div>
        <div class="page-actions">
          <a class="button-link" routerLink="/shipments">View shipments</a>
          <a class="button-link primary" routerLink="/orders">Create an order</a>
        </div>
      </header>
      <section class="cards" aria-label="Operations summary">
        <article class="card metric-card"><span class="page-kicker">Network</span><strong class="metric-value">{{ shipmentCount() }}</strong><p>Shipments</p></article>
        <article class="card metric-card"><span class="page-kicker">Attention</span><strong class="metric-value">{{ delayedShipments() }}</strong><p>Delayed shipments</p></article>
        <article class="card metric-card"><span class="page-kicker">Commerce</span><strong class="metric-value">{{ orderCount() }}</strong><p>Orders in progress</p></article>
        <article class="card metric-card"><span class="page-kicker">Decisions</span><strong class="metric-value">{{ pendingApprovals() }}</strong><p>Pending approvals</p></article>
        <article class="card metric-card"><span class="page-kicker">Automation</span><strong class="metric-value">{{ activeAgents() }}</strong><p>Running agent tasks</p></article>
      </section>
      @if (error()) {<p class="error" role="alert">{{ error() }}</p>}
      <section class="recent">
        <div class="section-heading">
          <div><span class="page-kicker">AI operations</span><h2>Recent investigations</h2></div>
          <a routerLink="/agent-control">Open agent control</a>
        </div>
        @if (recentTasks().length) {
          <ul>@for (task of recentTasks(); track task.id) {
            <li><a routerLink="/agent-control">{{ task.agentName }} · {{ task.status }}</a><time>{{ task.createdAt | date:'medium' }}</time></li>
          }</ul>
        } @else {
          <div class="empty-state"><span class="empty-state-mark">AI</span><div><strong>No investigations yet</strong><p>When an investigation runs, its status and activity will appear here.</p></div><a class="button-link" routerLink="/ai-copilot">Start an investigation</a></div>
        }
      </section>
    </main>
  `,
})
export class DashboardComponent {
  readonly shipmentCount = signal(0);
  readonly delayedShipments = signal(0);
  readonly orderCount = signal(0);
  readonly pendingApprovals = signal(0);
  readonly activeAgents = signal(0);
  readonly recentTasks = signal<AgentTask[]>([]);
  readonly error = signal('');

  constructor(private readonly api: ApiClientService, realtime: RealtimeService, destroyRef: DestroyRef) {
    void this.load();
    const events = realtime.connect({
      'shipment-delayed': () => void this.load(),
      'approval-updated': () => void this.load(),
      'action-executed': () => void this.load(),
    });
    destroyRef.onDestroy(() => events.close());
  }

  private async load(): Promise<void> {
    try {
      const [shipments, orders, approvals, agents] = await Promise.all([
        this.api.get<Shipment[]>('/shipments'),
        this.api.get<Order[]>('/orders'),
        this.api.get<Approval[]>('/approvals/pending'),
        this.api.get<AgentTask[]>('/agent-tasks'),
      ]);
      this.shipmentCount.set(shipments.length);
      this.delayedShipments.set(shipments.filter(shipment => shipment.status === 'Delayed').length);
      this.orderCount.set(orders.length);
      this.pendingApprovals.set(approvals.length);
      this.activeAgents.set(agents.filter(task => task.status === 'Running').length);
      this.recentTasks.set(agents.slice(0, 5));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load operations summary.');
    }
  }
}
