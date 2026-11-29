import { Component, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';

type Evaluation = {
  id: string;
  scenarioId: string;
  evaluatorType: string;
  overallScore: number;
  passed: boolean;
  createdAt: string;
  agentVersion?: string;
  promptVersion?: string;
  modelIdentifier?: string;
  inputTokens?: number;
  outputTokens?: number;
  estimatedCost?: number;
  scoresJson: string;
  failureReasonsJson: string;
};
type Comparison = {
  version: string;
  model: string;
  runs: number;
  passRate: string;
  averageScore: string;
  totalTokens: number;
  totalCost: string;
};

function compareByVersion(
  evaluations: Evaluation[],
  selectVersion: (item: Evaluation) => string | undefined,
): Comparison[] {
  const groups = new Map<string, { version: string; model: string; runs: Evaluation[] }>();
  for (const item of evaluations) {
    const version = selectVersion(item) ?? 'unknown';
    const model = item.modelIdentifier ?? 'unknown';
    const key = JSON.stringify([version, model]);
    const group = groups.get(key);
    if (group) {
      group.runs.push(item);
    } else {
      groups.set(key, { version, model, runs: [item] });
    }
  }

  return [...groups.values()].map(({ version, model, runs }) => ({
    version,
    model,
    runs: runs.length,
    passRate: (runs.filter(item => item.passed).length / runs.length * 100).toFixed(0),
    averageScore: (runs.reduce((sum, item) => sum + item.overallScore, 0) / runs.length).toFixed(2),
    totalTokens: runs.reduce((sum, item) => sum + (item.inputTokens ?? 0) + (item.outputTokens ?? 0), 0),
    totalCost: runs.reduce((sum, item) => sum + (item.estimatedCost ?? 0), 0).toFixed(4),
  }));
}

@Component({
  selector: 'app-evaluations',
  standalone: true,
  imports: [FormsModule],
  template: `
    <main>
      <h1>AI Evaluations</h1>
      <p class="muted">Repeatable quality, policy, and efficiency assessments for agent executions.</p>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

      <section class="cards">
        <article class="card"><strong>{{ total() }}</strong><span>Evaluated runs</span></article>
        <article class="card"><strong>{{ passRate() }}%</strong><span>Pass rate</span></article>
        <article class="card"><strong>{{ averageScore() }}</strong><span>Average score</span></article>
        <article class="card"><strong>{{ totalCost() }}</strong><span>Estimated cost</span></article>
      </section>

      <h2>Version comparisons</h2>
      <div class="comparison-grid">
        <section class="comparison-panel">
          <h3>Agent versions</h3>
          <table>
            <thead><tr><th>Agent version</th><th>Model</th><th>Runs</th><th>Pass rate</th><th>Avg. score</th><th>Tokens</th><th>Cost</th></tr></thead>
            <tbody>
              @for (item of agentComparisons(); track item.version + item.model) {
                <tr>
                  <td>{{ item.version }}</td><td>{{ item.model }}</td><td>{{ item.runs }}</td>
                  <td>{{ item.passRate }}%</td><td>{{ item.averageScore }}</td>
                  <td>{{ item.totalTokens }}</td><td>{{ item.totalCost }}</td>
                </tr>
              } @empty { <tr><td colspan="7">No agent-version runs to compare.</td></tr> }
            </tbody>
          </table>
        </section>
        <section class="comparison-panel">
          <h3>Prompt versions</h3>
          <table>
            <thead><tr><th>Prompt version</th><th>Model</th><th>Runs</th><th>Pass rate</th><th>Avg. score</th><th>Tokens</th><th>Cost</th></tr></thead>
            <tbody>
              @for (item of promptComparisons(); track item.version + item.model) {
                <tr>
                  <td>{{ item.version }}</td><td>{{ item.model }}</td><td>{{ item.runs }}</td>
                  <td>{{ item.passRate }}%</td><td>{{ item.averageScore }}</td>
                  <td>{{ item.totalTokens }}</td><td>{{ item.totalCost }}</td>
                </tr>
              } @empty { <tr><td colspan="7">No prompt-version runs to compare.</td></tr> }
            </tbody>
          </table>
        </section>
      </div>

      <h2>Evaluation history</h2>
      <input class="filter" [ngModel]="filter()" (ngModelChange)="filter.set($event)" placeholder="Filter scenarios, agent or prompt versions, or models">
      <table>
        <thead><tr><th>Scenario</th><th>Evaluator</th><th>Score</th><th>Result and details</th><th>Versions / model</th><th>Tokens / cost</th><th>Review</th></tr></thead>
        <tbody>
          @for (item of filtered(); track item.id) {
            <tr>
              <td>{{ item.scenarioId }}</td><td>{{ item.evaluatorType }}</td>
              <td><span class="score" [style.width.%]="item.overallScore * 100"></span>{{ item.overallScore }}</td>
              <td>{{ item.passed ? 'Passed' : 'Failed' }}<details><summary>Scores and failures</summary><pre>{{ item.scoresJson }}\n{{ item.failureReasonsJson }}</pre></details></td>
              <td>{{ item.agentVersion ?? 'n/a' }} / {{ item.promptVersion ?? 'n/a' }}<br>{{ item.modelIdentifier ?? 'n/a' }}</td>
              <td>{{ item.inputTokens ?? 0 }} / {{ item.outputTokens ?? 0 }}<br>{{ item.estimatedCost ?? 0 }}</td>
              <td><button (click)="review(item.id)">Review</button></td>
            </tr>
          } @empty { <tr><td colspan="7">No evaluations match the filter.</td></tr> }
        </tbody>
      </table>
    </main>
  `,
  styles: [`
    .cards{display:grid;grid-template-columns:repeat(4,1fr);gap:1rem;margin:1.5rem 0}
    .card{background:#fff;padding:1.2rem;border-radius:.7rem}
    .card strong,.card span{display:block}
    .card strong{font-size:1.6rem}
    .card span{color:#63718a;font-size:.78rem;margin-top:.3rem}
    .comparison-grid{display:grid;grid-template-columns:1fr 1fr;gap:1rem}
    .comparison-panel{min-width:0;overflow:auto;background:#fff;border:1px solid #e5e7eb;border-radius:.7rem;padding:.9rem}
    .comparison-panel h3{margin:.25rem .4rem;color:#203b46;font-size:.95rem}
    .filter{width:100%;padding:.7rem;border:1px solid #ccd6e4;border-radius:.45rem;margin:1rem 0}
    table{width:100%;background:#fff;border-collapse:collapse;margin-bottom:1.5rem}
    th,td{text-align:left;padding:.8rem;border-bottom:1px solid #e5e7eb}
    .comparison-panel th,.comparison-panel td{padding:.65rem .45rem;font-size:.76rem}
    .score{display:inline-block;height:.45rem;background:#4b83f0;border-radius:99px;margin-right:.5rem;vertical-align:middle}
    pre{white-space:pre-wrap;max-width:24rem}
    @media(max-width:1000px){.comparison-grid{grid-template-columns:1fr}}
    @media(max-width:800px){.cards{grid-template-columns:repeat(2,1fr)}}
  `],
})
export class EvaluationsComponent {
  constructor(private readonly api: ApiClientService) {}

  readonly evaluations = signal<Evaluation[]>([]);
  readonly error = signal('');
  readonly agentComparisons = computed(() =>
    compareByVersion(this.evaluations(), item => item.agentVersion));
  readonly promptComparisons = computed(() =>
    compareByVersion(this.evaluations(), item => item.promptVersion));
  readonly filter = signal('');
  readonly filtered = computed(() => {
    const value = this.filter().toLowerCase();
    return this.evaluations().filter(item =>
      `${item.scenarioId} ${item.agentVersion ?? ''} ${item.promptVersion ?? ''} ${item.modelIdentifier ?? ''}`
        .toLowerCase()
        .includes(value));
  });
  readonly total = computed(() => this.evaluations().length);
  readonly passRate = computed(() => this.total()
    ? Math.round(this.evaluations().filter(item => item.passed).length / this.total() * 100)
    : 0);
  readonly averageScore = computed(() => this.total()
    ? (this.evaluations().reduce((sum, item) => sum + item.overallScore, 0) / this.total()).toFixed(2)
    : '0.00');
  readonly totalCost = computed(() =>
    this.evaluations().reduce((sum, item) => sum + (item.estimatedCost ?? 0), 0).toFixed(4));

  ngOnInit(): void { void this.load(); }

  private async load(): Promise<void> {
    try {
      this.evaluations.set(await this.api.get<Evaluation[]>('/evaluations'));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load evaluations.');
    }
  }

  async review(evaluationId: string): Promise<void> {
    const notes = window.prompt('Review notes:', '') ?? '';
    const decision = window.prompt('Decision (Approved, Rejected, NeedsRevision):', 'Approved') ?? 'Approved';
    try {
      await this.api.post(`/evaluations/${evaluationId}/reviews`, { reviewer: 'development-user', decision, notes });
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not save evaluation review.');
    }
  }
}
