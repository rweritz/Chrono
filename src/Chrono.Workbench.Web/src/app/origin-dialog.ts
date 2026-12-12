import { AsyncPipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { catchError, of } from 'rxjs';
import { API, Origin, diagnostic } from './api';

@Component({
  selector: 'wb-origin-dialog',
  imports: [AsyncPipe, MatButtonModule, MatDialogModule],
  template: `
    <h2 mat-dialog-title>Displayed version origin</h2>
    <mat-dialog-content>
      @if (origin | async; as value) {
        <strong>{{ column.displayName }}</strong>
        <p>Version {{ value.versionId }}</p>
        <p>Formula revision {{ value.formulaRevisionId }} · Evaluator {{ value.evaluatorVersion }}</p>
        <pre>{{ value.expression }}</pre>
        <strong>Direct input versions</strong>
        @for (input of value.inputs; track input.seriesId) {
          <p><code>{{ input.formulaName }}</code> · {{ input.seriesId }}<br>Version {{ input.versionId }}</p>
        }
      } @else if (error) {
        <p role="alert">{{ error }}</p>
      } @else {
        <p role="status">Loading origin…</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions><button matButton mat-dialog-close>Close</button></mat-dialog-actions>
  `
})
export class OriginDialog {
  readonly column = inject<{ seriesId: string; displayName: string; resolvedVersionId: string }>(MAT_DIALOG_DATA);
  error = '';
  readonly origin = inject(HttpClient).get<Origin>(
    API + '/series/' + this.column.seriesId + '/versions/' + this.column.resolvedVersionId
  ).pipe(catchError(error => {
    this.error = diagnostic(error);
    return of(null);
  }));
}
