import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage, formatDate, initials, marketName } from '../../core/format';
import { CustomerProfile } from '../../core/models';

@Component({
  selector: 'app-customer-profile',
  imports: [MatButtonModule, MatIconModule, RouterLink],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Customer portal</div>
          <h1>My profile</h1>
          <p>Your contact details and policy membership.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/customer/policies"><mat-icon>policy</mat-icon>View policies</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading profile…</span></div>
      } @else if (profile(); as p) {
        <div class="content-grid content-grid-wide">
          <section class="card profile-card">
            <div class="profile-head">
              <div class="avatar avatar-lg">{{ initials(p.fullName) }}</div>
              <div>
                <h2>{{ p.fullName }}</h2>
                <p>{{ p.email }}</p>
                <span class="chip chip-info">Verified customer</span>
              </div>
            </div>
            <div class="detail-grid">
              <div class="detail-item">
                <span class="detail-label">Email address</span>
                <span class="detail-value">{{ p.email }}</span>
              </div>
              <div class="detail-item">
                <span class="detail-label">Mobile number</span>
                <span class="detail-value">{{ p.phone || '—' }}</span>
              </div>
              <div class="detail-item">
                <span class="detail-label">Home market</span>
                <span class="detail-value">{{ marketName(p.market) }} ({{ p.market }})</span>
              </div>
              <div class="detail-item">
                <span class="detail-label">Customer since</span>
                <span class="detail-value">{{ formatDate(p.memberSince) }}</span>
              </div>
              <div class="detail-item">
                <span class="detail-label">Active policies</span>
                <span class="detail-value">{{ p.activePolicies }} of {{ p.totalPolicies }}</span>
              </div>
              <div class="detail-item">
                <span class="detail-label">Customer reference</span>
                <span class="detail-value mono">{{ p.id }}</span>
              </div>
            </div>
          </section>

          <aside class="stack">
            <section class="card">
              <div class="card-header"><div><h2>Your cover</h2><p>Policies registered to your profile.</p></div></div>
              <div class="stat-row">
                <div class="mini-stat"><span class="mini-stat-value">{{ p.activePolicies }}</span><span class="mini-stat-label">Active policies</span></div>
                <div class="mini-stat"><span class="mini-stat-value">{{ p.totalPolicies }}</span><span class="mini-stat-label">Total policies</span></div>
              </div>
              <a mat-flat-button color="primary" routerLink="/customer/policies" class="full-width">View my policies</a>
            </section>
            <section class="callout callout-info">
              <div class="callout-icon"><mat-icon>shield</mat-icon></div>
              <div>
                <strong>Your data is protected</strong>
                <p>Access is secured with a signed JWT. You can only view your own policies, claims and documents.</p>
              </div>
            </section>
          </aside>
        </div>
      }
    </div>
  `,
})
export class CustomerProfileComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly profile = signal<CustomerProfile | null>(null);

  readonly formatDate = formatDate;
  readonly initials = initials;
  readonly marketName = marketName;

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.profile.set(await firstValueFrom(this.api.getCustomerProfile()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
