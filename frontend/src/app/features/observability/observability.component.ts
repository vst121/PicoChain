import { Component, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { ApiClientService } from '../../core/api-client.service';

type Health = { status: string; service: string };
type MonitoringAlert = { code: string; severity: string; title: string; message: string };
type Summary = { shipmentCount: number; delayedShipmentCount: number; runningAgentTaskCount: number; pendingApprovalCount: number; pendingOutboxCount: number; evaluationCount: number; evaluationPassRate: number; averageEvaluationScore: number; totalInputTokens: number; totalOutputTokens: number; estimatedAiCost: number; agentTasksLast24Hours: number; failedAgentTasksLast24Hours: number; averageAgentTaskDurationMsLast24Hours: number; alerts: MonitoringAlert[]; langfuseUrl: string | null; signozDashboardUrl: string | null };

@Component({
  selector: 'app-observability',
  standalone: true,
  template: `<main><h1>System Health</h1><p class="muted">Service health, workload, latency, errors, and persisted AI evaluation metrics.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}<p class="dashboard-links"><a [href]="environment.aspireDashboardUrl" target="_blank" rel="noopener noreferrer">Open local OpenTelemetry dashboard</a>@if (summary()?.signozDashboardUrl) {<a [href]="summary()?.signozDashboardUrl" target="_blank" rel="noopener noreferrer">Open SigNoz dashboard</a>}@if (summary()?.langfuseUrl) {<a [href]="summary()?.langfuseUrl" target="_blank" rel="noopener noreferrer">Open Langfuse trace explorer</a>}</p>@if (summary()?.alerts?.length) {<section class="alerts" aria-label="Operational alerts"><h2>Operational alerts</h2>@for (alert of summary()!.alerts; track alert.code) {<p class="alert" [class.critical]="alert.severity === 'critical'"><strong>{{ alert.title }}:</strong> {{ alert.message }}</p>}</section>} @else if (summary()) {<p class="healthy">No active operational alerts.</p>}<section class="cards"><article class="card"><h2>Platform readiness</h2><strong>{{ readiness() }}</strong><p>PostgreSQL and RabbitMQ checks</p></article><article class="card"><h2>Backend API</h2><strong>{{ api()?.status ?? 'Unavailable' }}</strong><p>{{ api()?.service ?? 'picochain-api' }}</p></article><article class="card"><h2>AI Service</h2><strong>{{ ai()?.status ?? 'Unavailable' }}</strong><p>{{ ai()?.service ?? 'picochain-ai-service' }}</p></article><article class="card"><h2>Delayed shipments</h2><strong>{{ summary()?.delayedShipmentCount ?? '—' }}</strong><p>of {{ summary()?.shipmentCount ?? '—' }} shipments</p></article><article class="card"><h2>Running agent tasks</h2><strong>{{ summary()?.runningAgentTaskCount ?? '—' }}</strong><p>Currently executing</p></article><article class="card"><h2>Agent task failures (24h)</h2><strong>{{ summary()?.failedAgentTasksLast24Hours ?? 0 }}</strong><p>{{ summary()?.agentTasksLast24Hours ?? 0 }} tasks in window</p></article><article class="card"><h2>Average task latency (24h)</h2><strong>{{ (summary()?.averageAgentTaskDurationMsLast24Hours ?? 0).toFixed(0) }} ms</strong><p>Completed tasks</p></article><article class="card"><h2>Pending approvals</h2><strong>{{ summary()?.pendingApprovalCount ?? '—' }}</strong><p>Awaiting decision</p></article><article class="card"><h2>Outbox backlog</h2><strong>{{ summary()?.pendingOutboxCount ?? '—' }}</strong><p>Unpublished events</p></article><article class="card"><h2>Evaluation pass rate</h2><strong>{{ ((summary()?.evaluationPassRate ?? 0) * 100).toFixed(0) }}%</strong><p>{{ summary()?.evaluationCount ?? 0 }} evaluation runs</p></article><article class="card"><h2>Average AI score</h2><strong>{{ (summary()?.averageEvaluationScore ?? 0).toFixed(2) }}</strong><p>{{ summary()?.totalInputTokens ?? 0 }} input / {{ summary()?.totalOutputTokens ?? 0 }} output tokens</p></article><article class="card"><h2>Estimated AI cost</h2><strong>{{ (summary()?.estimatedAiCost ?? 0).toFixed(4) }}</strong><p>Across persisted evaluations</p></article></section></main>`,
})
export class ObservabilityComponent {
  constructor(private readonly apiClient: ApiClientService) {}

  readonly environment = environment;
  readonly api = signal<Health | null>(null);
  readonly ai = signal<Health | null>(null);
  readonly readiness = signal('Unavailable');
  readonly summary = signal<Summary | null>(null);
  readonly error = signal('');

  ngOnInit(): void { void this.load(); }

  private async load(): Promise<void> {
    try {
      const [apiResponse, aiResponse, readinessResponse, summary] = await Promise.all([
        fetch(`${environment.apiBaseUrl.replace('/api/v1', '')}/health`),
        fetch(`${environment.apiBaseUrl.replace('/api/v1', '')}/health/ai`),
        fetch(`${environment.apiBaseUrl.replace('/api/v1', '')}/health/ready`),
        this.apiClient.get<Summary>('/monitoring/summary'),
      ]);
      if (apiResponse.ok) this.api.set(await apiResponse.json() as Health);
      if (aiResponse.ok) this.ai.set(await aiResponse.json() as Health);
      this.readiness.set(readinessResponse.ok ? 'Healthy' : 'Unavailable');
      this.summary.set(summary);
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load system health.');
    }
  }
}
