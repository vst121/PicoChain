import { DatePipe } from '@angular/common';
import { Component, DestroyRef, signal } from '@angular/core';
import { ApiClientService } from '../../core/api-client.service';
import { RealtimeService } from '../../core/realtime.service';

type Shipment = { id: string; status: string };
type Order = { id: string; status: string };
type Approval = { approvalRequestId: string };
type AgentTask = { id: string; agentName: string; status: string; createdAt: string; correlationId?: string };

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [DatePipe],
  template: `<main><h1>PicoChain Operations</h1><p class="muted">Logistics intelligence and controlled AI orchestration</p><section class="cards"><article class="card"><strong>{{ shipmentCount() }}</strong><p class="muted">Shipments</p></article><article class="card"><strong>{{ delayedShipments() }}</strong><p class="muted">Delayed shipments</p></article><article class="card"><strong>{{ orderCount() }}</strong><p class="muted">Orders</p></article><article class="card"><strong>{{ pendingApprovals() }}</strong><p class="muted">Pending approvals</p></article><article class="card"><strong>{{ activeAgents() }}</strong><p class="muted">Running agent tasks</p></article></section>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}<section class="recent"><h2>Recent investigations</h2>@if (recentTasks().length) {<ul>@for (task of recentTasks(); track task.id) {<li><a href="/agent-control">{{ task.agentName }} · {{ task.status }}</a><time>{{ task.createdAt | date:'medium' }}</time></li>}</ul>} @else {<p class="muted">No investigations have run yet.</p>}</section></main>`,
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
