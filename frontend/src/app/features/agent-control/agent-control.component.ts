import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';
import { RealtimeService } from '../../core/realtime.service';

type AgentTask = { id: string; agentName: string; taskType: string; status: string; createdAt: string; correlationId?: string; traceId?: string };
type AuditItem = { id: string; action: string; entityType: string; occurredAt: string; detailsJson?: string };

@Component({
  selector: 'app-agent-control',
  standalone: true,
  template: `
    <main>
      <h1>Agent Control &amp; Trace Explorer</h1>
      <p class="muted">Find an execution by task, trace, or correlation ID and inspect its recorded business activity.</p>
      @if (error()) {<p class="error" role="alert">{{ error() }}</p>}
      <label class="filter-label" for="trace-filter">Search executions</label>
      <input id="trace-filter" class="filter" [ngModel]="filter()" (ngModelChange)="filter.set($event)" placeholder="Task, trace, correlation, agent, or status">
      <table>
        <thead><tr><th>Agent</th><th>Task</th><th>Status</th><th>Trace ID</th><th>Correlation ID</th><th>Created</th><th></th></tr></thead>
        <tbody>
          @for (task of visibleTasks(); track task.id) {
            <tr>
              <td>{{ task.agentName }}</td>
              <td>{{ task.taskType }}</td>
              <td><span [class]="'status-pill ' + statusClass(task.status)">{{ task.status }}</span></td>
              <td><code>{{ task.traceId ?? 'Not recorded' }}</code></td>
              <td><code>{{ task.correlationId ?? 'Not recorded' }}</code></td>
              <td>{{ task.createdAt | date:'medium' }}</td>
              <td><button (click)="inspect(task)">Inspect</button></td>
            </tr>
          } @empty {
            <tr><td colspan="7">No executions match this search.</td></tr>
          }
        </tbody>
      </table>
      @if (selected()) {
        <section class="task-detail">
          <span class="page-kicker">Execution details</span>
          <h2>{{ selected()!.agentName }} · {{ selected()!.status }}</h2>
          <p>Task ID: <code>{{ selected()!.id }}</code></p>
          <p>Trace ID: <code>{{ selected()!.traceId ?? 'Not recorded' }}</code></p>
          <p>Correlation ID: <code>{{ selected()!.correlationId ?? 'Not recorded' }}</code></p>
          <h3>Recorded lifecycle and business activity</h3>
          <ul>
            @for (item of activity(); track item.id) {
              <li><strong>{{ item.action }}</strong> · {{ item.entityType }} · {{ item.occurredAt | date:'medium' }}</li>
            } @empty {
              <li>No audit records for this task correlation.</li>
            }
          </ul>
        </section>
      }
    </main>
  `,
  imports: [DatePipe, FormsModule],
})
export class AgentControlComponent {
  private readonly api = inject(ApiClientService);
  private readonly destroyRef = inject(DestroyRef);
  readonly tasks = signal<AgentTask[]>([]);
  readonly selected = signal<AgentTask | null>(null);
  readonly activity = signal<AuditItem[]>([]);
  readonly error = signal('');
  readonly filter = signal('');
  readonly visibleTasks = computed(() => {
    const query = this.filter().trim().toLocaleLowerCase();
    if (!query) return this.tasks();
    return this.tasks().filter(task => [
      task.agentName,
      task.taskType,
      task.status,
      task.id,
      task.traceId ?? '',
      task.correlationId ?? '',
    ].some(value => value.toLocaleLowerCase().includes(query)));
  });

  statusClass(status: string): string {
    return `status-${status.toLocaleLowerCase()}`;
  }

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
