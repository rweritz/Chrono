import { HttpClient } from '@angular/common/http';
import { Component, ViewContainerRef, computed, effect, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { firstValueFrom } from 'rxjs';
import { API, SeriesStatus, WindowColumn, diagnostic, readStatuses } from './api';
import { SheetStore } from './sheet-store';

@Component({
  selector: 'wb-status',
  styles: `
    button { text-align: left; text-decoration: underline dotted; text-underline-offset: 3px; }
    button:hover { text-decoration-style: solid; }
  `,
  template: `
    @if (column().kind === 'Derived') {
      <button type="button" class="freshness" [attr.data-state]="freshness()"
              [attr.aria-label]="'Calculation status for ' + column().displayName + ' · ' + freshness()"
              (click)="show()">
        {{ freshness() }}
        @if (earlier()) { · Showing earlier values }
      </button>
    }
  `
})
export class StatusComponent {
  private readonly dialog = inject(MatDialog);
  private readonly viewContainerRef = inject(ViewContainerRef);
  private readonly sheet = inject(SheetStore);
  readonly column = input.required<WindowColumn>();
  readonly status = computed(() => this.sheet.statuses().get(this.column().seriesId));
  readonly freshness = computed(() => this.status()?.freshness ?? this.column().freshness);
  readonly earlier = computed(() => {
    const column = this.column();
    const latest = this.status()?.currentVersionId ?? column.currentVersionId;
    return column.resolvedVersionId && (this.freshness() !== 'Current' || latest !== column.resolvedVersionId);
  });

  show() {
    this.dialog.open(StatusDialog, {
      data: this.column(), viewContainerRef: this.viewContainerRef, width: '500px', maxWidth: '96vw'
    });
  }
}

@Component({
  selector: 'wb-status-dialog',
  imports: [MatButtonModule, MatDialogModule],
  styles: `
    mat-dialog-content { overflow-wrap: anywhere; }
    p { margin: 8px 0; }
    .blocker { border-top: 1px solid var(--line); padding-block: 10px; }
  `,
  template: `
    <h2 mat-dialog-title>Calculation status</h2>
    <mat-dialog-content>
      <strong>{{ data.displayName }}</strong>
      @if (status(); as s) {
        <p>{{ s.freshness }}</p>
        @if (data.selection) {
          <p class="hint">{{ data.selection === 'Pinned' ? 'Pinned' : 'Follow Current' }}
            · {{ data.resolvedVersionId ?? 'No displayed version' }}</p>
        }
        @if (s.attemptId) {
          <p class="hint">Attempt {{ s.attemptId }} · {{ s.attemptStatus }}</p>
        }
        @if (s.detail) { <p>{{ s.detail }}</p> }
        @if (s.errorAt) { <p>Timestamp {{ s.errorAt }}</p> }
        @if (s.errorStart != null) { <p>Position {{ s.errorStart + 1 }} in the desired formula</p> }
        @if (s.nextRetryAt) { <p>Next automatic retry · {{ s.nextRetryAt }}</p> }
        @if (s.canRetry) {
          <p class="hint">Fix the formula or its inputs if the same error persists.</p>
          <button matButton="outlined" [disabled]="busy()" (click)="retry(s)">Retry calculation</button>
        }
        @if (s.blockingSeriesIds?.length) {
          <p>Resolve these upstream calculations first.</p>
          @for (blocker of blockers(); track blocker.seriesId) {
            <div class="blocker">
              <strong>{{ blocker.displayName }}</strong> · {{ blocker.freshness }}
              @if (blocker.detail) { <p>{{ blocker.detail }}</p> }
              @if (blocker.canRetry) {
                <button matButton="outlined" [disabled]="busy()" (click)="retry(blocker)">
                  Retry {{ blocker.displayName }}
                </button>
              }
            </div>
          }
        }
      } @else { <p role="status">Loading status…</p> }
      @if (error() || blockerError() || sheet.pollError()) {
        <p role="alert">{{ error() || blockerError() || 'Status updates are unavailable. Retrying…' }}</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions><button matButton mat-dialog-close>Close</button></mat-dialog-actions>
  `
})
export class StatusDialog {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(MatSnackBar);
  readonly data = inject<Pick<WindowColumn, 'seriesId' | 'displayName'> & Partial<WindowColumn>>(MAT_DIALOG_DATA);
  readonly sheet = inject(SheetStore);
  readonly status = computed(() => this.sheet.statuses().get(this.data.seriesId));
  readonly blockers = signal<SeriesStatus[]>([]);
  readonly error = signal('');
  readonly blockerError = signal('');
  readonly busy = signal(false);

  constructor() {
    this.sheet.pollNow();
    effect(onCleanup => {
      const ids = this.status()?.blockingSeriesIds ?? [];
      if (!ids.length) {
        this.blockers.set([]);
        this.blockerError.set('');
        return;
      }
      const request = readStatuses(this.http, ids).subscribe({
        next: statuses => {
          this.blockerError.set('');
          this.blockers.set(statuses);
        },
        error: err => {
          this.blockers.set([]);
          this.blockerError.set(diagnostic(err));
        }
      });
      onCleanup(() => request.unsubscribe());
    });
  }

  async retry(target: SeriesStatus) {
    if (!target.canRetry || !target.attemptId || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.post(API + '/series/' + target.seriesId + '/recalculation', null,
        { params: { attemptId: target.attemptId } }));
      this.toast.open('Retry requested', 'Dismiss', { duration: 3000 });
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.sheet.pollNow();
      this.busy.set(false);
    }
  }
}
