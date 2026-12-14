// Page behaviour: the menu on narrow screens, the theme, the group dialogs, selects that submit
// on change and the period fields of the operation filters.
(() => {
    'use strict';

    // The theme: as the system has it, or chosen here. js/theme.js applies a stored choice early.
    const themes = [
        { value: null, label: 'Тема: як у системі' },
        { value: 'light', label: 'Тема: світла' },
        { value: 'dark', label: 'Тема: темна' },
    ];

    function currentTheme() {
        return themes.find((theme) => theme.value === (document.documentElement.dataset.theme ?? null)) ?? themes[0];
    }

    function showTheme() {
        document.querySelectorAll('[data-theme-button]').forEach((button) => {
            button.textContent = currentTheme().label;
        });
    }

    function cycleTheme() {
        const next = themes[(themes.indexOf(currentTheme()) + 1) % themes.length];
        try {
            if (next.value) {
                localStorage.setItem('theme', next.value);
            } else {
                localStorage.removeItem('theme');
            }
        } catch {
            // Without storage the choice lasts until the page changes.
        }
        if (next.value) {
            document.documentElement.dataset.theme = next.value;
        } else {
            delete document.documentElement.dataset.theme;
        }
        showTheme();
        document.dispatchEvent(new CustomEvent('themechange'));
    }

    showTheme();
    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
        if (!document.documentElement.dataset.theme) {
            document.dispatchEvent(new CustomEvent('themechange'));
        }
    });

    function showDialog(id, fill) {
        const dialog = document.getElementById(id);
        if (!dialog) {
            return;
        }
        dialog.querySelector('form')?.reset();
        // Come back to the page as it is now: htmx may have changed its address since it loaded.
        const returnUrl = dialog.querySelector('[name="returnUrl"]');
        if (returnUrl) {
            returnUrl.value = window.location.pathname + window.location.search;
        }
        fill?.(dialog);
        // The count of a group's operations follows the fields; ask for it as they are now.
        const preview = dialog.querySelector('[data-group-preview]');
        if (preview) {
            preview.textContent = '';
            dialog.querySelector('[data-group-match]')?.dispatchEvent(new Event('input', { bubbles: true }));
        }
        dialog.showModal();
    }

    document.addEventListener('click', (event) => {
        const trigger = event.target.closest('[data-action]');
        if (!trigger) {
            // A click on the backdrop of a modal dialog targets the <dialog> element itself.
            if (event.target instanceof HTMLDialogElement) {
                event.target.close();
            }
            return;
        }

        const data = trigger.dataset;
        switch (data.action) {
            case 'open-menu':
                document.getElementById('menu')?.showModal();
                break;
            case 'cycle-theme':
                cycleTheme();
                break;
            case 'create-group':
                showDialog('create-group-dialog');
                break;
            case 'edit-group':
                showDialog('edit-group-dialog', (dialog) => {
                    const categoryIds = (data.categoryIds || '').split(',').filter(Boolean);
                    dialog.querySelector('[name="editGroupId"]').value = data.groupId;
                    dialog.querySelector('[name="name"]').value = data.groupName;
                    dialog.querySelector('[name="keywords"]').value = data.keywords || '';
                    dialog.querySelectorAll('[name="categoryIds"]').forEach((box) => {
                        box.checked = categoryIds.includes(box.value);
                    });
                });
                break;
            case 'delete-group':
                showDialog('delete-group-dialog', (dialog) => {
                    dialog.querySelector('[name="deleteGroupId"]').value = data.groupId;
                    dialog.querySelector('[data-field="group-name"]').textContent = data.groupName;
                });
                break;
            case 'close-dialog':
                trigger.closest('dialog')?.close();
                break;
        }
    });

    document.addEventListener('change', (event) => {
        const select = event.target.closest('select[data-autosubmit]');
        select?.form?.requestSubmit();
    });

    // Typed dates mean «own dates», and a preset clears them. Captured, so that the form is
    // consistent before htmx reads it.
    function syncPeriod(event) {
        const field = event.target;
        const form = field.form;
        if (!form) {
            return;
        }
        if (field.matches('[data-period-date]')) {
            form.querySelector('[data-period-select]').value = 'custom';
        } else if (field.matches('[data-period-select]') && field.value !== 'custom') {
            form.querySelectorAll('[data-period-date]').forEach((input) => {
                input.value = '';
            });
        }
    }

    document.addEventListener('input', syncPeriod, true);
    document.addEventListener('change', syncPeriod, true);

    // Short messages after a change made without reloading the page: the server names them in
    // the HX-Trigger header (see Htmx.Toast). The region is a polite live region, so they are read out.
    document.addEventListener('toast', (event) => {
        const region = document.getElementById('toasts');
        if (!region || !event.detail?.message) {
            return;
        }
        const toast = document.createElement('p');
        toast.className = 'toast';
        toast.dataset.tone = event.detail.isError ? 'bad' : 'good';
        toast.textContent = event.detail.message;
        region.append(toast);
        setTimeout(() => toast.remove(), 6000);
    });

    // A request that failed changes nothing on the page, so say so. A form that was sent goes back
    // to what the page showed (a category list shows the saved category again). Previews and the
    // sync status are asked for again on their own: nothing is said about them.
    function requestFailed(event, message) {
        const verb = event.detail.requestConfig?.verb;
        if (verb === 'get' && event.detail.target?.id !== 'transaction-results') {
            return;
        }
        if (verb !== 'get') {
            event.detail.elt.closest?.('form')?.reset();
        }
        document.dispatchEvent(new CustomEvent('toast', { detail: { message, isError: true } }));
    }

    document.addEventListener('htmx:responseError', (event) =>
        requestFailed(event, 'Не вдалося: сервер відповів помилкою. Оновіть сторінку й спробуйте ще раз.'));
    document.addEventListener('htmx:sendError', (event) =>
        requestFailed(event, 'Немає зв’язку із сервером. Перевірте мережу й спробуйте ще раз.'));

    // A change in a row brings the list back drawn anew. htmx puts the keyboard back on a field with
    // the same id; when that field is gone (a button that disappeared, a row that left the list),
    // it goes to the row's category or to the title of the results.
    let changedRow = null;
    document.addEventListener('htmx:beforeRequest', (event) => {
        changedRow = event.detail.elt.closest?.('[data-transaction]')?.id ?? null;
    });
    document.addEventListener('htmx:afterSettle', (event) => {
        if (!changedRow || event.detail.target?.id !== 'transaction-results') {
            return;
        }
        const row = document.getElementById(changedRow);
        changedRow = null;
        if (document.activeElement && document.activeElement !== document.body) {
            return;
        }
        (row?.querySelector('select') ?? document.querySelector('[data-results-title]'))?.focus({ preventScroll: true });
    });

    // Filters left empty stay out of the address that htmx requests and shows.
    document.addEventListener('htmx:configRequest', (event) => {
        if (event.detail.verb !== 'get') {
            return;
        }
        const parameters = event.detail.parameters;
        [...parameters.keys()]
            .filter((key) => parameters.getAll(key).every((value) => value === ''))
            .forEach((key) => parameters.delete(key));
    });
})();
