import {
  AfterViewInit,
  Component,
  ElementRef,
  OnDestroy,
  input,
  output,
  viewChild,
} from '@angular/core';

/**
 * Reusable modal built on the native <dialog> element (focus trap, backdrop and aria-modal come for free).
 * Create it with @if when it should be open; it closes via Escape, the X button or a click on the backdrop.
 * Usage: <app-modal title="Edit" (closed)="...">content</app-modal>
 */
@Component({
  selector: 'app-modal',
  standalone: true,
  template: `
    <dialog
      #dlg
      class="modal"
      [attr.aria-labelledby]="titleId"
      (cancel)="$event.preventDefault(); closed.emit()"
      (click)="onBackdrop($event)"
    >
      <div class="modal__panel">
        <header class="modal__header">
          <h2 [id]="titleId">{{ title() }}</h2>
          <button type="button" class="modal__close" aria-label="Close" (click)="closed.emit()">
            ×
          </button>
        </header>
        <ng-content />
      </div>
    </dialog>
  `,
  styleUrl: './modal.scss',
})
export class Modal implements AfterViewInit, OnDestroy {
  private static next = 0;
  readonly titleId = `modal-title-${Modal.next++}`;
  title = input.required<string>();
  closed = output<void>();
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');

  ngAfterViewInit(): void {
    this.dlg().nativeElement.showModal?.();
  }
  ngOnDestroy(): void {
    this.dlg().nativeElement.close?.();
  }
  onBackdrop(event: MouseEvent): void {
    if (event.target === this.dlg().nativeElement) this.closed.emit(); // click outside the panel
  }
}
