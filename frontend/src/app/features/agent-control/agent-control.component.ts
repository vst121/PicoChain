import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { ApiClientService } from '../../core/api-client.service';
import { RealtimeService } from '../../core/realtime.service';

type AgentTask = { id: string; agentName: string; taskType: string; status: string; createdAt: string; correlationId?: string; traceId?: string };
type AuditItem = { id: string; action: string; entityType: string; occurredAt: string; detailsJson?: string };

@Component({
  selector: 'app-agent-control',
  standalone: true,
  template: `<main><h1>Agent Control Center</h1><p class="muted">Execution state, correlation, and audit history from the backend.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}<table><thead><tr><th>Agent</th><th>Task</th><th>Status</th><th>Created</th><th></th></tr></thead><tbody>@for (task of tasks(); track task.id) {<tr><td>{{ task.agentName }}</td><td>{{ task.taskType }}</td><td>{{ task.status }}</td><td>{{ task.createdAt | date:'medium' }}</td><td><button (click)="inspect(task)">Inspect</button></td></tr>} @empty {<tr><td colspan="5">No agent tasks have run.</td></tr>}</tbody></table>@if (selected()) {<section class="task-detail"><h2>{{ selected()!.agentName }} · {{ selected()!.status }}</h2><p>Task ID: <code>{{ selected()!.id }}</code></p><p>Trace ID: <code>{{ selected()!.traceId ?? 'Not recorded' }}</code></p><p>Correlation ID: <code>{{ selected()!.correlationId ?? 'Not recorded' }}</code></p><h3>Recorded lifecycle and business activity</h3><ul>@for (item of activity(); track item.id) {<li><strong>{{ item.action }}</strong> · {{ item.entityType }} · {{ item.occurredAt | date:'medium' }}</li>} @empty {<li>No audit records for this task correlation.</li>}</ul></section>}</main>`,
  styles: ['table{width:100%;background:#fff;border-collapse:collapse}th,td{text-align:left;padding:1rem;border-bottom:1px solid #e5e7eb}'],
  imports: [DatePipe],
})
export class AgentControlComponent {
  private readonly api = inject(ApiClientService);
  private readonly destroyRef = inject(DestroyRef);
  readonly tasks = signal<AgentTask[]>([]);
  readonly selected = signal<AgentTask | null>(null);
  readonly activity = signal<AuditItem[]>([]);
  readonly error = signal('');

  constructor(realtime: RealtimeService) {
    void this.load();
    const events = realtime.connect({
      'agent-task-started': () => void this.load(),
      'agent-task-failed': () => void this.load(),
      'agent-task-completed': () => void this.load(),
    });
    this.destroyRef.onDestroy(() => events.close());
  }

  private async load(): Promise<void> {
    try {
      this.tasks.set(await this.api.get<AgentTask[]>('/agent-tasks'));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load agent tasks.');
    }
  }

  async inspect(task: AgentTask): Promise<void> {
    this.selected.set(task);
    this.activity.set([]);
    if (!task.correlationId) return;
    try {
      this.activity.set(await this.api.get<AuditItem[]>(`/audit?correlationId=${encodeURIComponent(task.correlationId)}&limit=100`));
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load task activity.');
    }
  }
}
