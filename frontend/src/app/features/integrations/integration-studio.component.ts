import { JsonPipe } from '@angular/common';
import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';

type Transformation = { operation: string; arguments: Record<string, string> };
type Mapping = {
  sourcePath: string;
  targetField: string;
  transformations: Transformation[];
  confidence: number;
  rationale: string;
};
type ValidationRule = { sourcePath: string; ruleType: string; severity: string; description: string };
type TestCase = { name: string; payload: Record<string, unknown>; expectedValid: boolean; expectedFindings: string[] };
type IntegrationAnalysis = {
  integrationName: string;
  targetResource: string;
  mappings: Mapping[];
  validationRules: ValidationRule[];
  testCases: TestCase[];
  findings: string[];
  redactedValueCount: number;
  agentVersion: string;
  promptVersion: string;
  modelIdentifier: string;
  inputTokens: number;
  outputTokens: number;
  estimatedCost: number;
};
type IntegrationAnalysisResponse = { analysis: IntegrationAnalysis; agentTaskId: string };

@Component({
  selector: 'app-integration-studio',
  standalone: true,
  imports: [FormsModule, JsonPipe],
  template: `
    <main>
      <header class="page-heading">
        <div>
          <span class="page-kicker">Integration workspace</span>
          <h1>Integration Studio</h1>
          <p>Turn a partner's OpenAPI document and sample payloads into reviewable mapping proposals.</p>
        </div>
      </header>
      <aside class="notice">
        <strong>Read-only analysis.</strong> The Integration Agent does not contact partner systems, execute mappings,
        or change business data. Common personal and credential fields are redacted before model submission.
      </aside>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      @if (message()) { <p class="success" role="status">{{ message() }}</p> }

      <form class="input-panel" (ngSubmit)="analyze()">
        <div class="form-heading">
          <div><span class="page-kicker">01 / Source definition</span><h2>Provide integration inputs</h2></div>
          <span class="size-note">JSON OpenAPI 3.x · up to 100 KB · 1–5 samples, 50 KB total</span>
        </div>
        <div class="field-row">
          <label>Integration name<input name="integrationName" [(ngModel)]="integrationName" maxlength="100" required></label>
          <label>Canonical resource
            <select name="targetResource" [(ngModel)]="targetResource">
              <option value="Order">Order</option>
              <option value="Shipment">Shipment</option>
            </select>
          </label>
        </div>
        <div class="editor-grid">
          <label>OpenAPI JSON
            <textarea name="apiSpecification" [(ngModel)]="apiSpecification" spellcheck="false" required></textarea>
          </label>
          <label>Sample payloads (JSON array)
            <textarea name="samplePayloads" [(ngModel)]="samplePayloads" spellcheck="false" required></textarea>
          </label>
        </div>
        <div class="form-actions">
          <span>Only Order and Shipment canonical fields are supported.</span>
          <button class="primary" type="submit" [disabled]="busy() || !integrationName.trim()">
            {{ busy() ? 'Analyzing…' : 'Analyze integration' }}
          </button>
        </div>
      </form>

      @if (result(); as response) {
        <section class="results">
          <div class="result-heading">
            <div><span class="page-kicker">02 / Analysis results</span><h2>{{ response.analysis.integrationName }}</h2></div>
            <span class="resource-badge">{{ response.analysis.targetResource }} mapping</span>
          </div>
          <div class="metadata">
            <span><strong>{{ response.analysis.redactedValueCount }}</strong> values redacted</span>
            <span>{{ response.analysis.agentVersion }} / {{ response.analysis.promptVersion }}</span>
            <span>{{ response.analysis.inputTokens }} input · {{ response.analysis.outputTokens }} output tokens</span>
            <span>Task {{ response.agentTaskId }}</span>
          </div>
          @if (response.analysis.findings.length) {
            <section class="result-block"><h3>Findings</h3><ul>@for (finding of response.analysis.findings; track finding) { <li>{{ finding }}</li> }</ul></section>
          }
          <section class="result-block">
            <h3>Field mappings <span>{{ response.analysis.mappings.length }}</span></h3>
            <div class="mapping-list">
              @for (mapping of response.analysis.mappings; track mapping.sourcePath + mapping.targetField) {
                <article class="mapping">
                  <div class="mapping-fields"><code>{{ mapping.sourcePath }}</code><span aria-hidden="true">→</span><code>{{ mapping.targetField }}</code></div>
                  <p>{{ mapping.rationale }}</p>
                  <div class="mapping-meta">
                    <span>{{ (mapping.confidence * 100).toFixed(0) }}% confidence</span>
                    @for (step of mapping.transformations; track $index) { <span class="tag">{{ step.operation }}</span> }
                  </div>
                </article>
              } @empty { <p class="empty">No field mappings were proposed.</p> }
            </div>
          </section>
          <div class="result-columns">
            <section class="result-block">
              <h3>Validation rules <span>{{ response.analysis.validationRules.length }}</span></h3>
              @for (rule of response.analysis.validationRules; track rule.sourcePath + rule.ruleType) {
                <article class="rule">
                  <span class="severity" [class.warning]="rule.severity === 'warning'">{{ rule.severity }}</span>
                  <strong>{{ rule.ruleType }} · {{ rule.sourcePath }}</strong><p>{{ rule.description }}</p>
                </article>
              } @empty { <p class="empty">No validation rules were proposed.</p> }
            </section>
            <section class="result-block">
              <h3>Generated test cases <span>{{ response.analysis.testCases.length }}</span></h3>
              @for (testCase of response.analysis.testCases; track testCase.name) {
                <details class="test-case">
                  <summary><strong>{{ testCase.name }}</strong><span [class.invalid]="!testCase.expectedValid">{{ testCase.expectedValid ? 'Expected valid' : 'Expected invalid' }}</span></summary>
                  <pre>{{ testCase.payload | json }}</pre>
                  @if (testCase.expectedFindings.length) { <ul>@for (finding of testCase.expectedFindings; track finding) { <li>{{ finding }}</li> }</ul> }
                </details>
              } @empty { <p class="empty">No test cases were generated.</p> }
            </section>
          </div>
          <footer class="result-footer">Model {{ response.analysis.modelIdentifier }} · Estimated cost {{ response.analysis.estimatedCost }}</footer>
        </section>
      }
    </main>
  `,
  styles: [`
    .notice{margin:0 0 1.2rem;padding:1rem 1.2rem;border:1px solid #d5e9e3;border-radius:.75rem;color:#315b54;background:#f0f8f5;font-size:.86rem;line-height:1.55}
    .input-panel,.results{margin:1rem 0 1.35rem;padding:clamp(1.1rem,2.4vw,1.7rem);border:1px solid #e3eaec;border-radius:1rem;background:#fff;box-shadow:var(--shadow-card)}
    .form-heading,.result-heading,.form-actions{display:flex;align-items:center;justify-content:space-between;gap:1rem}
    .form-heading h2,.result-heading h2{margin:.1rem 0 0;color:#203b46;font-size:1.18rem;letter-spacing:-.025em}
    .size-note,.form-actions>span{color:#71818b;font-size:.75rem}
    .field-row{display:grid;grid-template-columns:2fr 1fr;gap:1rem;margin:1.25rem 0}
    label{display:grid;gap:.45rem;color:#39525b;font-size:.78rem;font-weight:700}
    input,select,textarea{width:100%;border:1px solid #d5e0e2;border-radius:.6rem;color:#233b44;background:#fbfcfc}
    input,select{min-height:2.7rem;padding:.65rem .75rem}
    textarea{min-height:19rem;padding:.8rem;font-family:Consolas,"Cascadia Code",monospace;font-size:.76rem;line-height:1.55;resize:vertical}
    .editor-grid{display:grid;grid-template-columns:1fr 1fr;gap:1rem}
    .form-actions{margin-top:1rem}
    .form-actions button{min-width:11rem}
    .result-heading{align-items:flex-start}
    .resource-badge,.tag{padding:.32rem .62rem;border:1px solid #d6e8e2;border-radius:999px;color:#17675b;background:#f1f8f5;font-size:.7rem;font-weight:750}
    .metadata{display:flex;flex-wrap:wrap;gap:.5rem 1.2rem;margin:1rem 0;padding:.85rem 0;border-top:1px solid #edf1f2;border-bottom:1px solid #edf1f2;color:#647585;font-size:.72rem}
    .metadata strong{color:#17675b}
    .result-block{margin-top:1.3rem}
    .result-block h3{display:flex;align-items:center;gap:.55rem;margin:0 0 .75rem;color:#24414b;font-size:.95rem}
    .result-block h3 span{display:inline-grid;min-width:1.45rem;height:1.45rem;place-items:center;border-radius:50%;color:#526c73;background:#eff3f4;font-size:.68rem}
    .mapping-list{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,320px),1fr));gap:.7rem}
    .mapping,.rule,.test-case{padding:.9rem 1rem;border:1px solid #e7edef;border-radius:.7rem;background:#fbfcfc}
    .mapping-fields{display:flex;flex-wrap:wrap;align-items:center;gap:.6rem;color:#678079}
    code{padding:.25rem .4rem;border-radius:.3rem;color:#165c52;background:#eaf4f1;font-size:.76rem}
    .mapping p,.rule p{margin:.65rem 0;color:#657780;font-size:.78rem;line-height:1.5}
    .mapping-meta{display:flex;flex-wrap:wrap;align-items:center;gap:.45rem;color:#71818b;font-size:.69rem}
    .result-columns{display:grid;grid-template-columns:1fr 1fr;gap:1rem}
    .rule{margin:.5rem 0}
    .rule strong{margin-left:.5rem;color:#344e57;font-size:.77rem}
    .severity{padding:.2rem .42rem;border-radius:.3rem;color:#a33e36;background:#fbefed;font-size:.64rem;font-weight:800;text-transform:uppercase}
    .severity.warning{color:#8a681d;background:#fbf5e5}
    .test-case{display:block;margin:.5rem 0}
    .test-case summary{display:flex;justify-content:space-between;gap:.6rem;cursor:pointer;color:#344e57;font-size:.76rem}
    .test-case summary span{color:#177252;font-size:.68rem}.test-case summary .invalid{color:#a33e36}
    pre{overflow:auto;padding:.75rem;border-radius:.45rem;background:#f0f3f4;font-size:.72rem}
    .empty{color:#7a8990;font-size:.78rem}
    .result-footer{margin-top:1.1rem;color:#77868d;font-size:.7rem}
    .error,.success{padding:.7rem .9rem;border-radius:.55rem;font-size:.82rem}.success{color:#17675b;background:#edf7f3}
    @media(max-width:760px){.field-row,.editor-grid,.result-columns{grid-template-columns:1fr}.form-heading,.form-actions{align-items:flex-start;flex-direction:column}.form-actions button{width:100%}}
  `],
})
export class IntegrationStudioComponent {
  constructor(private readonly api: ApiClientService) {}

  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly result = signal<IntegrationAnalysisResponse | null>(null);
  integrationName = '';
  targetResource: 'Order' | 'Shipment' = 'Order';
  apiSpecification = JSON.stringify({
    openapi: '3.0.3',
    info: { title: 'Partner Orders API', version: '1.0.0' },
    paths: { '/orders': { post: { summary: 'Create a partner order' } } },
  }, null, 2);
  samplePayloads = JSON.stringify([{ order_no: 'ORD-1001', email: 'buyer@example.com' }], null, 2);

  async analyze(): Promise<void> {
    this.error.set('');
    this.message.set('');
    this.result.set(null);

    let apiSpecification: unknown;
    let samplePayloads: unknown;
    try {
      apiSpecification = JSON.parse(this.apiSpecification) as unknown;
      samplePayloads = JSON.parse(this.samplePayloads) as unknown;
    } catch {
      this.error.set('Both inputs must contain valid JSON.');
      return;
    }

    if (!Array.isArray(samplePayloads) ||
        samplePayloads.length < 1 ||
        samplePayloads.length > 5 ||
        samplePayloads.some(value => value === null || typeof value !== 'object' || Array.isArray(value))) {
      this.error.set('Sample payloads must be a JSON array containing between 1 and 5 objects.');
      return;
    }

    this.busy.set(true);
    try {
      const response = await this.api.post<IntegrationAnalysisResponse>('/copilot/analyze-integration', {
        integrationName: this.integrationName.trim(),
        targetResource: this.targetResource,
        correlationId: crypto.randomUUID(),
        apiSpecification,
        samplePayloads,
      });
      this.result.set(response);
      this.message.set('Analysis complete. Review proposals before using them in an integration.');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Integration analysis failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
