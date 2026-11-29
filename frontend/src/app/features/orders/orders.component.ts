import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiClientService } from '../../core/api-client.service';

type Order = { id: string; orderNumber: string; customerId: string; customerName: string; status: string; itemCount: number };
type ValidationResult = { orderId: string; status: string; errors: string[] };
type Customer = { id: string; customerNumber: string; name: string };
type Product = { id: string; sku: string; name: string };
type CreateOrderResult = { orderId: string; status: string; validationErrors: string[] };
type OrderReview = {
  orderId: string;
  orderNumber: string;
  status: string;
  customerName: string;
  validationPassed: boolean;
  validationErrors: string[];
  findings: string[];
  evidence: string[];
  recommendedNextStep: string;
  inventoryChecked: boolean;
  agentVersion: string;
  promptVersion: string;
};
type OrderReviewResponse = { review: OrderReview; agentTaskId: string };

@Component({
  selector: 'app-orders',
  standalone: true,
  imports: [FormsModule],
  template: `<main><h1>Orders</h1><p class="muted">Create and validate orders against customer, product, and quantity requirements.</p>@if (error()) {<p class="error" role="alert">{{ error() }}</p>}@if (message()) {<p role="status">{{ message() }}</p>}<form class="order-form" (ngSubmit)="create()"><h2>New order</h2><label>Order number<input name="orderNumber" [(ngModel)]="orderNumber" required></label><label>Customer<select name="customer" [(ngModel)]="customerId" required><option value="">Choose customer</option>@for (customer of customers(); track customer.id) {<option [value]="customer.id">{{ customer.customerNumber }} · {{ customer.name }}</option>}</select></label><label>Product<select name="product" [(ngModel)]="productId" required><option value="">Choose product</option>@for (product of products(); track product.id) {<option [value]="product.id">{{ product.sku }} · {{ product.name }}</option>}</select></label><label>Quantity<input name="quantity" type="number" min="1" [(ngModel)]="quantity" required></label><button [disabled]="busy() || !orderNumber || !customerId || !productId">Create order</button></form><table><thead><tr><th>Order</th><th>Customer</th><th>Status</th><th>Items</th><th>Validation</th><th>AI review</th></tr></thead><tbody>@for (order of orders(); track order.id) {<tr><td>{{ order.orderNumber }}</td><td>{{ order.customerName }}</td><td>{{ order.status }}</td><td>{{ order.itemCount }}</td><td><button (click)="validate(order)" [disabled]="busy()">{{ order.status === 'Validated' ? 'Revalidate' : 'Validate' }}</button></td><td><button (click)="reviewOrder(order)" [disabled]="busy()">Review</button></td></tr>} @empty {<tr><td colspan="6">No orders found.</td></tr>}</tbody></table>@if (validationErrors().length) {<section class="validation-errors"><h2>Validation findings</h2><ul>@for (item of validationErrors(); track item) {<li>{{ item }}</li>}</ul></section>}@if (agentReview()) {<section class="order-review"><h2>Order Agent review · {{ agentReview()!.review.orderNumber }}</h2><p>This is a read-only recommendation; no order changes were made.</p><p><strong>Validation:</strong> {{ agentReview()!.review.validationPassed ? 'Passed' : 'Requires review' }} · <strong>Inventory checked:</strong> {{ agentReview()!.review.inventoryChecked ? 'Yes' : 'No' }}</p>@if (agentReview()!.review.validationErrors.length) {<h3>Validation issues</h3><ul>@for (item of agentReview()!.review.validationErrors; track item) {<li>{{ item }}</li>}</ul>}<h3>Findings</h3><ul>@for (item of agentReview()!.review.findings; track item) {<li>{{ item }}</li>}</ul><h3>Evidence</h3><ul>@for (item of agentReview()!.review.evidence; track item) {<li>{{ item }}</li>}</ul><p><strong>Recommended next step:</strong> {{ agentReview()!.review.recommendedNextStep }}</p><small>{{ agentReview()!.review.agentVersion }} / {{ agentReview()!.review.promptVersion }} · Task {{ agentReview()!.agentTaskId }}</small></section>}</main>`,
  styles: ['.order-form{display:grid;grid-template-columns:repeat(auto-fit,minmax(12rem,1fr));gap:.8rem;align-items:end;background:#fff;padding:1rem;margin:1rem 0;border-radius:.7rem}.order-form label{display:grid;gap:.35rem}.order-form input,.order-form select{padding:.55rem;border:1px solid #ccd6e4;border-radius:.4rem}.order-review{margin:1rem 0;padding:1.2rem;background:#fff;border:1px solid #e5e7eb;border-radius:.7rem}.order-review h2{margin-top:0}.order-review li{margin:.4rem 0}table{width:100%;background:#fff;border-collapse:collapse}th,td{text-align:left;padding:.8rem;border-bottom:1px solid #e5e7eb}'],
})
export class OrdersComponent {
  readonly orders = signal<Order[]>([]);
  readonly customers = signal<Customer[]>([]);
  readonly products = signal<Product[]>([]);
  readonly error = signal('');
  readonly message = signal('');
  readonly validationErrors = signal<string[]>([]);
  readonly agentReview = signal<OrderReviewResponse | null>(null);
  readonly busy = signal(false);
  orderNumber = '';
  customerId = '';
  productId = '';
  quantity = 1;

  constructor(private readonly api: ApiClientService) { void this.load(); }

  private async load(): Promise<void> {
    try {
      const [orders, customers, products] = await Promise.all([
        this.api.get<Order[]>('/orders'),
        this.api.get<Customer[]>('/customers'),
        this.api.get<Product[]>('/products'),
      ]);
      this.orders.set(orders);
      this.customers.set(customers);
      this.products.set(products);
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load orders.');
    }
  }

  async create(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    this.validationErrors.set([]);
    this.agentReview.set(null);
    try {
      const result = await this.api.post<CreateOrderResult>('/orders', {
        orderNumber: this.orderNumber,
        customerId: this.customerId,
        items: [{ productId: this.productId, quantity: Number(this.quantity) }],
      });
      this.message.set(result.validationErrors.length
        ? `Order created as ${result.status}; resolve its validation findings before processing.`
        : 'Order created and validated.');
      this.validationErrors.set(result.validationErrors);
      this.orderNumber = '';
      this.customerId = '';
      this.productId = '';
      this.quantity = 1;
      await this.load();
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Order creation failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async validate(order: Order): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    this.validationErrors.set([]);
    this.agentReview.set(null);
    try {
      const result = await this.api.post<ValidationResult>(`/orders/${order.id}/validate`);
      this.orders.update(items => items.map(item => item.id === order.id ? { ...item, status: result.status } : item));
      this.validationErrors.set(result.errors);
      this.message.set(result.errors.length
        ? `${order.orderNumber} requires correction before processing.`
        : `${order.orderNumber} passed validation.`);
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Order validation failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async reviewOrder(order: Order): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    this.agentReview.set(null);
    try {
      const result = await this.api.post<OrderReviewResponse>('/copilot/review-order', {
        orderId: order.id,
        correlationId: crypto.randomUUID(),
      });
      this.agentReview.set(result);
      this.message.set(`${order.orderNumber} reviewed. The Order Agent did not change the order.`);
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Order review failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
