import { Component, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { ApiClientService } from '../../core/api-client.service';

type Approval = { approvalRequestId: string; proposalId?: string; actionType?: string; status?: string; evidenceSummary?: string; parametersJson?: string };
type ApprovalDecision = { proposalId?: string; approvalStatus: string };
type ActionResult = { shipmentStatus: string };

@Component({
  selector: 'app-approvals',
  standalone: true,
  template: `<main><h1>Approval Center</h1><p class="muted">Business-critical actions require backend-enforced approval.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}@if (message()) {<p role="status">{{ message() }}</p>} @if (approvals().length === 0) {<p>No pending approvals.</p>} @for (approval of approvals(); track approval.approvalRequestId) {<article class="approval"><h2>{{ approval.actionType ?? 'Proposed action' }}</h2><p>{{ approval.evidenceSummary ?? 'Review the investigation evidence before deciding.' }}</p><details><summary>Parameters</summary><pre>{{ approval.parametersJson }}</pre></details><button (click)="decide(approval.approvalRequestId, 'approve')">Approve</button><button (click)="decide(approval.approvalRequestId, 'reject')">Reject</button></article>}</main>`,
  styles: ['.approval{background:#fff;padding:1rem;margin:1rem 0;border-radius:10px}button{margin-right:.5rem;padding:.5rem 1rem}'],
})
export class ApprovalsComponent {
  constructor(private readonly api: ApiClientService) {}

  readonly approvals = signal<Approval[]>([]);
  readonly message = signal('');
  readonly error = signal('');

  ngOnInit(): void {
    void this.load();
    const events = new EventSource(`${environment.apiBaseUrl.replace('/api/v1', '')}/api/v1/events`);
    events.addEventListener('approval-updated', () => void this.load());
    events.addEventListener('action-executed', () => void this.load());
    this.events = events;
  }

  private events?: EventSource;

  ngOnDestroy(): void {
    this.events?.close();
  }

  private async load(): Promise<void> {
    try {
      this.approvals.set(await this.api.get<Approval[]>('/approvals/pending'));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load approvals.');
    }
  }

  async decide(id: string, decision: 'approve' | 'reject'): Promise<void> {
    this.error.set('');
    try {
      const result = await this.api.post<ApprovalDecision>(`/approvals/${id}/${decision}`);
      if (decision === 'approve' && result.proposalId) {
        const execution = await this.api.post<ActionResult>(`/action-proposals/${result.proposalId}/execute`);
        this.message.set(`Approved action executed. Shipment is now ${execution.shipmentStatus}.`);
      } else if (decision === 'reject') {
        this.message.set('Action proposal rejected.');
      }
      this.approvals.update(items => items.filter(item => item.approvalRequestId !== id));
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not resolve this approval.');
    }
  }
}
