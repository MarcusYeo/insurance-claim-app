import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  formatDateTime,
  marketName,
  money,
  myr,
  statusLabel,
  statusTone,
  timeAgo,
} from '../../core/format';
import { ExposureResponse } from '../../core/models';
import { MetricCardComponent } from '../../shared/metric-card.component';

@Component({
  selector: 'app-manager-exposure',
  imports: [RouterLink, MatButtonModule, MatIconModule, MetricCardComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal · exclusive access</div>
          <h1>Outstanding liability exposure</h1>
          <p>Consolidated reserve, payment and exposure position across all APAC claims, reported in MYR.</p>
        </div>
        <div class="page-actions">
          <button mat-stroked-button type="button" (click)="load()" [disabled]="loading()"><mat-icon>refresh</mat-icon>Refresh projection</button>
          <a mat-flat-button color="primary" routerLink="/manager/exposure-history"><mat-icon>history</mat-icon>Exposure history</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger" role="alert"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <div class="sync-banner">
        <div class="sync-banner-left">
          <span class="sync-dot" [class.live]="!!exposure()?.summary?.lastUpdatedAt"></span>
          <div>
            <strong>Asynchronous exposure projection</strong>
            <span>
              @if (exposure()?.summary?.lastUpdatedAt) {
                Last successful update {{ formatDateTime(exposure()!.summary.lastUpdatedAt) }} ({{ timeAgo(exposure()!.summary.lastUpdatedAt) }}). Updated by the Exposure Worker from Kafka topic claim-events.
              } @else {
                No projected exposure yet. Events are processed asynchronously by the Exposure Worker.
              }
            </span>
          </div>
        </div>
        <span class="chip chip-purple"><mat-icon>lock</mat-icon>Claims Manager only</span>
      </div>

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading exposure projection…</span></div>
      } @else if (exposure(); as e) {
        <div class="metric-grid metric-grid-5">
          @for (card of cards(); track card.label) {
            <app-metric-card [label]="card.label" [value]="card.value" [hint]="card.hint" [icon]="card.icon" [tone]="card.tone" />
          }
        </div>

        <div class="callout callout-info exposure-formula">
          <div class="callout-icon"><mat-icon>functions</mat-icon></div>
          <div>
            <strong>Exposure calculation</strong>
            <p>Outstanding exposure = current estimated reserve − total payments made. Each claim event carries a full financial snapshot; the worker ignores duplicate event IDs and stale claim versions. Non-MYR amounts are converted using the configured RM1 exchange rates.</p>
          </div>
        </div>

        <div class="stack">
          <section class="card">
            <div class="card-header"><div><h2>Exposure by market</h2><p>MYR equivalent, aggregated from projected claims.</p></div></div>
            <div class="table-wrap">
              <table class="data-table compact-table">
                <thead><tr><th>Market</th><th class="text-right">Claims</th><th class="text-right">Claimed</th><th class="text-right">Reserve</th><th class="text-right">Paid</th><th class="text-right">Outstanding exposure</th></tr></thead>
                <tbody>
                  @for (row of e.byMarket; track row.market) {
                    <tr>
                      <td><span class="market-badge">{{ row.market }}</span> {{ marketName(row.market) }}</td>
                      <td class="text-right">{{ row.claimCount }}</td>
                      <td class="text-right">{{ myr(row.claimedMyr) }}</td>
                      <td class="text-right">{{ myr(row.estimatedReserveMyr) }}</td>
                      <td class="text-right">{{ myr(row.totalPaidMyr) }}</td>
                      <td class="text-right"><strong>{{ myr(row.outstandingExposureMyr) }}</strong></td>
                    </tr>
                  }
                  @if (e.byMarket.length === 0) { <tr><td colspan="6" class="empty-cell">No projected exposure by market.</td></tr> }
                </tbody>
              </table>
            </div>
          </section>

          <section class="card">
            <div class="card-header"><div><h2>Exposure by claim type</h2><p>Motor versus property liability.</p></div></div>
            <div class="table-wrap">
              <table class="data-table compact-table">
                <thead><tr><th>Claim type</th><th class="text-right">Claims</th><th class="text-right">Reserve</th><th class="text-right">Paid</th><th class="text-right">Outstanding exposure</th></tr></thead>
                <tbody>
                  @for (row of e.byClaimType; track row.claimType) {
                    <tr>
                      <td><span class="type-pill"><mat-icon>{{ row.claimType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>{{ claimTypeLabel(row.claimType) }}</span></td>
                      <td class="text-right">{{ row.claimCount }}</td>
                      <td class="text-right">{{ myr(row.estimatedReserveMyr) }}</td>
                      <td class="text-right">{{ myr(row.totalPaidMyr) }}</td>
                      <td class="text-right"><strong>{{ myr(row.outstandingExposureMyr) }}</strong></td>
                    </tr>
                  }
                  @if (e.byClaimType.length === 0) { <tr><td colspan="5" class="empty-cell">No projected exposure by claim type.</td></tr> }
                </tbody>
              </table>
            </div>
          </section>
        </div>

        <section class="card">
          <div class="card-header"><div><h2>Exposure by claim status</h2><p>Where liability sits across the claim lifecycle.</p></div></div>
          <div class="table-wrap">
            <table class="data-table compact-table">
              <thead><tr><th>Status</th><th class="text-right">Claims</th><th class="text-right">Claimed</th><th class="text-right">Reserve</th><th class="text-right">Approved</th><th class="text-right">Paid</th><th class="text-right">Outstanding exposure</th></tr></thead>
              <tbody>
                @for (row of e.byStatus; track row.status) {
                  <tr>
                    <td><span [class]="'chip chip-' + statusTone(row.status)">{{ statusLabel(row.status) }}</span></td>
                    <td class="text-right">{{ row.claimCount }}</td>
                    <td class="text-right">{{ myr(row.claimedMyr) }}</td>
                    <td class="text-right">{{ myr(row.estimatedReserveMyr) }}</td>
                    <td class="text-right">{{ myr(row.approvedMyr) }}</td>
                    <td class="text-right">{{ myr(row.totalPaidMyr) }}</td>
                    <td class="text-right"><strong>{{ myr(row.outstandingExposureMyr) }}</strong></td>
                  </tr>
                }
                @if (e.byStatus.length === 0) { <tr><td colspan="7" class="empty-cell">No projected exposure by status.</td></tr> }
              </tbody>
            </table>
          </div>
        </section>

        <section class="card">
          <div class="card-header"><div><h2>Individual claim exposure</h2><p>Latest projected snapshot per claim, highest outstanding exposure first. Original currency and MYR shown.</p></div><span class="count-badge">{{ e.byClaim.length }}</span></div>
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claim</th><th>Market / type</th><th>Status</th><th class="text-right">Claimed (local)</th><th class="text-right">Exposure (local)</th><th class="text-right">Reserve (MYR)</th><th class="text-right">Paid (MYR)</th><th class="text-right">Exposure (MYR)</th><th>Last event</th><th></th>
                </tr>
              </thead>
              <tbody>
                @for (claim of e.byClaim; track claim.claimId) {
                  <tr>
                    <td><a class="table-link" [routerLink]="['/manager/claims', claim.claimId]">{{ claim.claimNumber }}</a><div class="cell-sub">v{{ claim.version }} · {{ claim.currency }}</div></td>
                    <td><span class="market-badge">{{ claim.market }}</span> {{ claimTypeLabel(claim.claimType) }}</td>
                    <td><span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span></td>
                    <td class="text-right">{{ money(claim.claimedAmount, claim.currency) }}</td>
                    <td class="text-right"><strong>{{ money(claim.outstandingExposure, claim.currency) }}</strong></td>
                    <td class="text-right">{{ myr(claim.estimatedReserveMyr) }}</td>
                    <td class="text-right">{{ myr(claim.totalPaidMyr) }}</td>
                    <td class="text-right"><strong>{{ myr(claim.outstandingExposureMyr) }}</strong></td>
                    <td>{{ timeAgo(claim.lastProcessedAt) }}<div class="cell-sub">{{ formatDateTime(claim.lastProcessedAt) }}</div></td>
                    <td class="text-right"><a mat-icon-button [routerLink]="['/manager/claims', claim.claimId]" aria-label="Open claim"><mat-icon>chevron_right</mat-icon></a></td>
                  </tr>
                }
                @if (e.byClaim.length === 0) { <tr><td colspan="10" class="empty-cell">No projected claims yet.</td></tr> }
              </tbody>
            </table>
          </div>
        </section>
      }
    </div>
  `,
})
export class ManagerExposureComponent {
  private readonly api = inject(ApiService);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly exposure = signal<ExposureResponse | null>(null);

  readonly cards = computed(() => {
    const e = this.exposure();
    if (!e) return [];
    const s = e.summary;
    return [
      { label: 'Outstanding liability exposure', value: myr(s.outstandingExposureMyr), hint: 'Reserve less payments · MYR', icon: 'account_balance', tone: 'red' },
      { label: 'Estimated reserves', value: myr(s.estimatedReserveMyr), hint: 'Consolidated current reserve', icon: 'savings', tone: 'teal' },
      { label: 'Approved amount', value: myr(s.approvedMyr), hint: 'Approved settlements to date', icon: 'verified', tone: 'blue' },
      { label: 'Total payments made', value: myr(s.totalPaidMyr), hint: 'Consolidated recorded payments', icon: 'payments', tone: 'green' },
      { label: 'Total claimed', value: myr(s.claimedMyr), hint: `${s.claimCount} projected claims · ${s.openClaimCount} open`, icon: 'request_quote', tone: 'navy' },
    ];
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly formatDateTime = formatDateTime;
  readonly marketName = marketName;
  readonly money = money;
  readonly myr = myr;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly timeAgo = timeAgo;

  ngOnInit(): void {
    void this.load();
  }

  async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.exposure.set(await firstValueFrom(this.api.getManagerExposure()));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
