import { Component, DestroyRef, inject, signal } from '@angular/core';
import { ApiClientService } from '../../core/api-client.service';
import { RealtimeService } from '../../core/realtime.service';

type Shipment = { id: string; shipmentNumber: string; status: string; eventCount: number };

@Component({
  selector: 'app-shipments',
  standalone: true,
  template: `<main><h1>Shipments</h1><p class="muted">Canonical shipment status from the PicoChain backend.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}<table><thead><tr><th>Shipment</th><th>Status</th><th>Events</th><th>Action</th></tr></thead><tbody>@for (shipment of shipments(); track shipment.id) {<tr><td>{{ shipment.shipmentNumber }}</td><td>{{ shipment.status }}</td><td>{{ shipment.eventCount }}</td><td><button (click)="markDelayed(shipment.id)" [disabled]="shipment.status === 'Delayed' || busy()">{{ shipment.status === 'Delayed' ? 'Already delayed' : 'Mark delayed' }}</button></td></tr>} @empty {<tr><td colspan="4">No shipments found.</td></tr>}</tbody></table></main>`,
  styles: ['table{width:100%;background:#fff;border-collapse:collapse}th,td{text-align:left;padding:1rem;border-bottom:1px solid #e5e7eb}button{padding:.4rem .7rem}'],
})
export class ShipmentsComponent {
  private readonly api = inject(ApiClientService);
  private readonly destroyRef = inject(DestroyRef);
  readonly shipments = signal<Shipment[]>([]);
  readonly error = signal('');
  readonly busy = signal(false);

  constructor(realtime: RealtimeService) {
    void this.load();
    const events = realtime.connect({
      'shipment-delayed': () => void this.load(),
      'action-executed': () => void this.load(),
    });
    this.destroyRef.onDestroy(() => events.close());
  }

  private async load(): Promise<void> {
    try {
      this.shipments.set(await this.api.get<Shipment[]>('/shipments'));
      this.error.set('');
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load shipments.');
    }
  }

  async markDelayed(id: string): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.post<void>(`/shipments/${id}/delay`, { reason: 'Delay reported from operations dashboard' });
      await this.load();
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not mark shipment delayed.');
    } finally {
      this.busy.set(false);
    }
  }
}
