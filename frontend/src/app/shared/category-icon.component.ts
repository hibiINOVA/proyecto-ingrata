import { Component, Input } from '@angular/core';

@Component({
  selector: 'app-category-icon',
  standalone: true,
  template: `
    <span class="category-icon" aria-hidden="true">
      @switch (tipo) {
        @case ('bottle') {
          <svg viewBox="0 0 24 24" focusable="false">
            <path d="M9 2h6v3l-1 1v2.2c0 .5.2 1 .6 1.4l.8.8c1 1 1.6 2.4 1.6 3.8V20a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2v-5.8c0-1.4.6-2.8 1.6-3.8l.8-.8c.4-.4.6-.9.6-1.4V6L9 5V2Zm2 2h2V3h-2v1Zm1 6.4c-.3.4-.7.8-1.1 1.2-.7.7-1.1 1.6-1.1 2.6V19h4.4v-4.8c0-1-.4-1.9-1.1-2.6-.4-.4-.8-.8-1.1-1.2Z" />
          </svg>
        }
        @case ('can') {
          <svg viewBox="0 0 24 24" focusable="false">
            <path d="M7 2h10l1 3v14l-1 3H7l-1-3V5l1-3Zm1.5 2-.3 1h7.6l-.3-1h-7ZM8 7v10h8V7H8Zm.2 12 .3 1h7l.3-1H8.2Z" />
          </svg>
        }
        @default {
          <svg viewBox="0 0 24 24" focusable="false">
            <path d="m12 2 9 4.5v11L12 22l-9-4.5v-11L12 2Zm0 2.2L6.4 7 12 9.8 17.6 7 12 4.2ZM5 8.6v7.7l6 3v-7.7l-6-3Zm8 10.7 6-3V8.6l-6 3v7.7Z" />
          </svg>
        }
      }
    </span>
  `,
})
export class CategoryIconComponent {
  @Input() category = '';

  get tipo(): 'bottle' | 'can' | 'box' {
    const category = this.category
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .toLowerCase();

    if (/(destilado|licor|vino|tequila|ron|vodka|whisky|mezcal)/.test(category)) {
      return 'bottle';
    }
    if (/(refresco|mezclador|soda)/.test(category)) {
      return 'can';
    }
    return 'box';
  }
}
