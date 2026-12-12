// Page behaviour: the mobile sidebar, the category dialogs and selects that submit on change.
(() => {
    'use strict';

    function showDialog(id, fill) {
        const dialog = document.getElementById(id);
        if (!dialog) {
            return;
        }
        dialog.querySelector('form')?.reset();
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
            case 'create-category':
                showDialog('create-category-dialog');
                break;
            case 'edit-category':
                showDialog('edit-category-dialog', (dialog) => {
                    const baseIds = (data.baseIds || '').split(',').filter(Boolean);
                    dialog.querySelector('[name="editCategoryId"]').value = data.categoryId;
                    dialog.querySelector('[name="name"]').value = data.categoryName;
                    dialog.querySelectorAll('[name="baseCategoryIds"]').forEach((box) => {
                        box.checked = baseIds.includes(box.value);
                    });
                });
                break;
            case 'delete-category':
                showDialog('delete-category-dialog', (dialog) => {
                    dialog.querySelector('[name="deleteCategoryId"]').value = data.categoryId;
                    dialog.querySelector('[data-field="category-name"]').textContent = data.categoryName;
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
})();
