import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { firstValueFrom } from 'rxjs';
import { API, Origin, WindowColumn, diagnostic } from './api';

@Component({
  selector: 'wb-origin-dialog',
  imports: [MatButtonModule, MatDialogModule],
  template: `
    <h2 mat-dialog-title>{{ path.length ? 'Linked version origin' : 'Displayed version origin' }}</h2>
    <mat-dialog-content>
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (busy()) { <p role="status">Loading origin…</p> }
      @if (origin(); as value) {
        <strong>{{ value.displayName }} · v{{ value.revisionNumber }} · {{ value.operation }}</strong>
        <p>Version {{ value.versionId }}</p>
        <p class="hint">{{ value.pointCount }} points · {{ value.minAt }} – {{ value.maxAt }}</p>
        @if (value.formulaRevisionId) {
          <p>Formula revision {{ value.formulaRevisionId }}</p>
          <p>Evaluator {{ value.evaluatorVersion }} · {{ value.missingValuePolicy }}</p>
          <pre>{{ value.expression }}</pre>
          <strong>Direct input versions</strong>
          @for (input of value.inputs; track input.seriesId) {
            <button class="origin-link" [disabled]="busy()" [attr.aria-label]="'View input ' + input.formulaName"
                    (click)="open(input.seriesId, input.versionId)">
              <code>{{ input.formulaName }}</code> · {{ input.seriesId }}<br>Version {{ input.versionId }}
            </button>
          }
        }
        @if (value.predecessorId; as previous) {
          <button class="origin-link" aria-label="Predecessor" [disabled]="busy()"
                  (click)="open(value.seriesId, previous)">Predecessor · {{ previous }}</button>
        }
        @if (value.restoredFromVersionId; as restored) {
          <button class="origin-link" aria-label="Restored from" [disabled]="busy()"
                  (click)="open(value.seriesId, restored)">Restored from · {{ restored }}</button>
        }
      }
    </mat-dialog-content>
    <mat-dialog-actions>
      @if (path.length) { <button matButton [disabled]="busy()" (click)="back()">Back</button> }
      <button matButton mat-dialog-close>Close</button>
    </mat-dialog-actions>
  `
})
export class OriginDialog {
  private readonly http = inject(HttpClient);
  readonly path: Origin[] = [];
  readonly origin = signal<Origin | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');

  constructor() {
    const column = inject<WindowColumn>(MAT_DIALOG_DATA);
    this.open(column.seriesId, column.resolvedVersionId!);
  }

  async open(seriesId: string, versionId: string) {
    this.busy.set(true);
    this.error.set('');
    try {
      const next = await firstValueFrom(this.http.get<Origin>(API + '/series/' + seriesId + '/versions/' + versionId));
      const current = this.origin();
      if (current) this.path.push(current);
      this.origin.set(next);
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  back() {
    this.error.set('');
    this.origin.set(this.path.pop()!);
  }
}
