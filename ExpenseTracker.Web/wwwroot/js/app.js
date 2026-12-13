// Page behaviour: the mobile sidebar, the group dialogs, selects that submit on change and the
// period fields of the operation filters.
(() => {
    'use strict';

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
            case 'toggle-sidebar':
                document.getElementById('sidebar')?.classList.toggle('translate-x-full');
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
