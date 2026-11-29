import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';

type Investigation = { probable_cause: string; decision_summary: string; evidence: string[]; recommended_action: string; agent_version: string; prompt_version: string; model_identifier: string; input_tokens: number; output_tokens: number; estimated_cost: number };
type CopilotResult = { investigation: Investigation; agentTaskId: string; proposal?: { approvalRequestId: string } | null };
type Evaluation = { passed: boolean; overallScore: number };

@Component({
  selector: 'app-ai-copilot',
  standalone: true,
  imports: [FormsModule],
  template: `<main><h1>AI Copilot</h1><p class="muted">Investigations are executed by the AI service through the governed backend gateway.</p><label>Shipment ID <input [(ngModel)]="shipmentId" placeholder="00000000-0000-0000-0000-000000000000"></label><button (click)="investigate()" [disabled]="busy()">{{ busy() ? 'Investigating…' : 'Investigate delay' }}</button>@if (error()) {<p class="error">{{ error() }}</p>} @if (result()) {<article><h2>{{ result().investigation.probable_cause }}</h2><p>{{ result().investigation.decision_summary }}</p><h3>Evidence</h3><ul>@for (item of result().investigation.evidence; track item) {<li>{{ item }}</li>}</ul><p><strong>Recommendation:</strong> {{ result().investigation.recommended_action }}</p><p><strong>Approval request:</strong> {{ result().proposal?.approvalRequestId ?? 'not created' }}</p>@if (evaluation()) {<p><strong>Evaluation:</strong> {{ evaluation().passed ? 'Passed' : 'Failed' }} ({{ evaluation().overallScore }})</p>}</article>}</main>`,
  styles: ['label{display:block;margin:1rem 0}input{display:block;width:28rem;max-width:100%;padding:.6rem}button{padding:.6rem 1rem}.error{color:#b42318}article{background:#fff;padding:1rem;margin-top:1rem;border-radius:10px}'],
})
export class AiCopilotComponent {
  constructor(private readonly api: ApiClientService) {}

  shipmentId = '';
  readonly busy = signal(false);
  readonly error = signal('');
  readonly result = signal<CopilotResult | null>(null);
  readonly evaluation = signal<Evaluation | null>(null);

  async investigate(): Promise<void> {
    this.busy.set(true); this.error.set(''); this.result.set(null);
    try {
      const correlationId = crypto.randomUUID();
      const body = await this.api.post<CopilotResult>('/copilot/investigate', {
        shipmentId: this.shipmentId,
        correlationId,
      }, undefined, { 'X-Correlation-ID': correlationId });
      this.result.set(body);
      this.evaluation.set(await this.api.post<Evaluation>('/evaluations', {
        agentTaskId: body.agentTaskId,
        scenarioId: 'copilot-shipment-delay',
        result: body.investigation,
        agentVersion: body.investigation.agent_version,
        promptVersion: body.investigation.prompt_version,
        modelIdentifier: body.investigation.model_identifier,
        inputTokens: body.investigation.input_tokens,
        outputTokens: body.investigation.output_tokens,
        estimatedCost: body.investigation.estimated_cost,
      }));
    } catch (error) { this.error.set(error instanceof Error ? error.message : 'Investigation failed'); }
    finally { this.busy.set(false); }
  }
}
