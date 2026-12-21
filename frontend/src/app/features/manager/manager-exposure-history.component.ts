import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  eventLabel,
  formatDateTime,
  MARKETS,
  myr,
  statusLabel,
  statusTone,
  timeAgo,
} from '../../core/format';
import { ExposureHistoryResponse } from '../../core/models';
import { TrendChartComponent, TrendPoint } from '../../shared/trend-chart.component';

@Component({
  selector: 'app-manager-exposure-history',
  imports: [RouterLink, ReactiveFormsModule, MatButtonModule, MatIconModule, MatFormFieldModule, MatSelectModule, MatPaginatorModule, TrendChartComponent],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims manager portal · exclusive access</div>
          <h1>Exposure history</h1>
          <p>Outstanding exposure trend and every projected claim event processed by the Exposure Worker.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/manager/exposure"><mat-icon>account_balance</mat-icon>Current exposure</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <div class="sync-banner">
        <div class="sync-banner-left">
          <span class="sync-dot" [class.live]="!!history()?.lastUpdatedAt"></span>
          <div>
            <strong>Projection freshness</strong>
            <span>
              @if (history()?.lastUpdatedAt) {
                Last successful update {{ formatDateTime(history()!.lastUpdatedAt) }} ({{ timeAgo(history()!.lastUpdatedAt) }}). Events are processed idempotently from Kafka topic claim-events.
              } @else {
                No exposure events have been projected yet.
              }
            </span>
          </div>
        </div>
        <span class="chip chip-purple"><mat-icon>lock</mat-icon>Claims Manager only</span>
      </div>

      <form [formGroup]="filterForm" (ngSubmit)="applyFilters()" class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Trend window</mat-label>
          <mat-select formControlName="days">
            <mat-option [value]="7">Last 7 days</mat-option>
            <mat-option [value]="14">Last 14 days</mat-option>
            <mat-option [value]="30">Last 30 days</mat-option>
            <mat-option [value]="60">Last 60 days</mat-option>
            <mat-option [value]="90">Last 90 days</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Event type</mat-label>
          <mat-select formControlName="eventType">
            <mat-option value="">All events</mat-option>
            @for (event of eventTypes; track event) { <mat-option [value]="event">{{ eventLabel(event) }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Market</mat-label>
          <mat-select formControlName="market">
            <mat-option value="">All markets</mat-option>
            @for (market of markets; track market.code) { <mat-option [value]="market.code">{{ market.code }} · {{ market.name }}</mat-option> }
          </mat-select>
        </mat-form-field>
        <div class="filter-actions">
          <button mat-flat-button color="primary" type="submit"><mat-icon>filter_alt</mat-icon>Apply</button>
          <button mat-stroked-button type="button" (click)="resetFilters()">Reset</button>
        </div>
      </form>

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading exposure history…</span></div>
      } @else if (history(); as h) {
        <section class="card chart-card">
          <div class="card-header"><div><h2>Outstanding exposure trend</h2><p>End-of-day outstanding exposure and cumulative payments in MYR, reconstructed from projected snapshots.</p></div></div>
          <app-trend-chart [points]="trendPoints()" primaryLabel="Outstanding exposure" secondaryLabel="Total paid" />
        </section>

        <section class="card">
          <div class="card-header"><div><h2>Projected exposure events</h2><p>{{ h.events.totalCount }} event{{ h.events.totalCount === 1 ? '' : 's' }} match the selected filters.</p></div></div>
          @if (h.events.items.length === 0) {
            <div class="empty-state compact-empty"><div class="empty-icon"><mat-icon>history</mat-icon></div><h3>No events found</h3><p>Adjust the filters or wait for new claim events to be processed.</p></div>
          } @else {
            <div class="table-wrap">
              <table class="data-table">
                <thead>
                  <tr><th>Occurred</th><th>Processed</th><th>Claim</th><th>Event</th><th>Version</th><th>Market</th><th>Status</th><th class="text-right">Reserve (MYR)</th><th class="text-right">Paid (MYR)</th><th class="text-right">Outstanding exposure (MYR)</th></tr>
                </thead>
                <tbody>
                  @for (item of h.events.items; track item.eventId) {
                    <tr>
                      <td>{{ formatDateTime(item.occurredAt) }}</td>
                      <td>{{ timeAgo(item.processedAt) }}<div class="cell-sub">{{ formatDateTime(item.processedAt) }}</div></td>
                      <td><a class="table-link" [routerLink]="['/manager/claims', item.claimId]">{{ item.claimNumber }}</a><div class="cell-sub">{{ item.claimType }} · {{ item.currency }}</div></td>
                      <td><span [class]="'chip chip-' + eventTone(item.eventType)">{{ eventLabel(item.eventType) }}</span></td>
                      <td>v{{ item.version }}</td>
                      <td><span class="market-badge">{{ item.market }}</span></td>
                      <td><span [class]="'chip chip-' + statusTone(item.status)">{{ statusLabel(item.status) }}</span></td>
                      <td class="text-right">{{ myr(item.estimatedReserveMyr) }}</td>
                      <td class="text-right">{{ myr(item.totalPaidMyr) }}</td>
                      <td class="text-right"><strong>{{ myr(item.outstandingExposureMyr) }}</strong></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <mat-paginator
              [length]="h.events.totalCount"
              [pageSize]="pageSize"
              [pageIndex]="page() - 1"
              [pageSizeOptions]="[10, 15, 30]"
              (page)="onPage($event)"
              showFirstLastButtons
            />
          }
        </section>
      }
    </div>
  `,
})
export class ManagerExposureHistoryComponent {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly history = signal<ExposureHistoryResponse | null>(null);
  readonly page = signal(1);
  pageSize = 15;
  readonly markets = MARKETS;
  readonly eventTypes = ['ClaimSubmitted', 'ReserveChanged', 'ClaimApproved', 'ClaimRejected', 'PaymentMade', 'ClaimSettled'];

  readonly filterForm = this.fb.nonNullable.group({
    days: [14],
    eventType: [''],
    market: [''],
  });

  readonly trendPoints = computed<TrendPoint[]>(() => {
    const history = this.history();
    if (!history) return [];
    return history.trend.map((point) => ({
      label: this.shortDate(point.date),
      value: point.outstandingExposureMyr,
      secondary: point.totalPaidMyr,
    }));
  });

  readonly formatDateTime = formatDateTime;
  readonly timeAgo = timeAgo;
  readonly myr = myr;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly eventLabel = eventLabel;

  ngOnInit(): void {
    void this.load();
  }

  applyFilters(): void {
    this.page.set(1);
    void this.load();
  }

  resetFilters(): void {
    this.filterForm.reset({ days: 14, eventType: '', market: '' });
    this.page.set(1);
    void this.load();
  }

  onPage(event: PageEvent): void {
    this.pageSize = event.pageSize;
    this.page.set(event.pageIndex + 1);
    void this.load();
  }

  eventTone(eventType: string): string {
    switch (eventType) {
      case 'ClaimApproved':
        return 'teal';
      case 'ClaimRejected':
        return 'danger';
      case 'PaymentMade':
        return 'info';
      case 'ClaimSettled':
        return 'success';
      case 'ReserveChanged':
        return 'warning';
      default:
        return 'neutral';
    }
  }

  shortDate(value: string): string {
    const date = new Date(`${value}T00:00:00Z`);
    return new Intl.DateTimeFormat('en-MY', { day: '2-digit', month: 'short', timeZone: 'UTC' }).format(date);
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const raw = this.filterForm.getRawValue();
      this.history.set(
        await firstValueFrom(
          this.api.getManagerExposureHistory({
            days: Number(raw.days),
            eventType: raw.eventType,
            market: raw.market,
            page: this.page(),
            pageSize: this.pageSize,
          })
        )
      );
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
