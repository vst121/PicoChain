import { Component, computed, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';

type AuditItem = { id: string; action: string; entityType: string; actor?: string; correlationId?: string; occurredAt: string; detailsJson?: string };

@Component({
  selector: 'app-audit',
  standalone: true,
  imports: [FormsModule, DatePipe],
  template: `<main><h1>Business Activity Explorer</h1><p class="muted">Audit records correlated across shipment and agent workflows. Distributed span traces require Langfuse/OTLP configuration.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}<input class="filter" [(ngModel)]="correlationFilter" placeholder="Filter by correlation ID"><section class="trace-list">@for (item of filtered(); track item.id) {<article class="trace-step"><div class="marker"></div><div><div class="step-heading"><strong>{{ item.action }}</strong><span>{{ item.occurredAt | date:'medium' }}</span></div><p>{{ item.entityType }} · {{ item.actor ?? 'system' }}</p><code>{{ item.correlationId ?? 'No correlation ID' }}</code>@if (item.detailsJson) {<details><summary>Details</summary><pre>{{ item.detailsJson }}</pre></details>}</div></article>} @empty {<p>No audit records match the filter.</p>}</section></main>`,
  styles: ['.filter{width:100%;padding:.7rem;border:1px solid #ccd6e4;border-radius:.45rem;margin:1rem 0}.trace-list{background:#fff;border-radius:.8rem;padding:1.2rem 1.5rem}.trace-step{display:flex;gap:1rem;border-bottom:1px solid #edf0f5;padding:1rem 0}.trace-step:last-child{border-bottom:0}.marker{width:.7rem;height:.7rem;background:#4b83f0;border-radius:50%;margin-top:.3rem;flex-shrink:0}.step-heading{display:flex;gap:1rem;align-items:center}.step-heading span{color:#7b879a;font-size:.75rem}.trace-step p{margin:.35rem 0;color:#63718a}.trace-step code{font-size:.72rem;color:#536985}pre{white-space:pre-wrap}'],
})
export class AuditComponent {
  constructor(private readonly api: ApiClientService) {}

  readonly records = signal<AuditItem[]>([]);
  readonly error = signal('');
  correlationFilter = '';
  readonly filtered = computed(() => this.records().filter(item => (item.correlationId ?? '').toLowerCase().includes(this.correlationFilter.toLowerCase())));

  ngOnInit(): void { void this.load(); }

  private async load(): Promise<void> {
    try {
      this.records.set(await this.api.get<AuditItem[]>('/audit?limit=100'));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load audit activity.');
    }
  }
}
