// Charts of spending and income by month. Each <canvas data-chart="trend" data-source="id">
// reads its data from <script type="application/json" id="id">: labels, titles, expenses,
// income and urls (the page of each month). The same numbers are in a table next to the chart.
(() => {
    'use strict';

    if (typeof Chart === 'undefined') {
        return;
    }

    const money = new Intl.NumberFormat('uk-UA', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const compact = new Intl.NumberFormat('uk-UA', { notation: 'compact', maximumFractionDigits: 1 });
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

    // Colours come from the stylesheet (Styles/app.css), so that charts follow its palette.
    function color(name) {
        return getComputedStyle(document.documentElement).getPropertyValue(`--color-${name}`).trim();
    }

    function signed(value) {
        const sign = value > 0 ? '+' : value < 0 ? '−' : '';
        return `${sign}${money.format(Math.abs(value))} грн`;
    }

    function trend(canvas) {
        const source = document.getElementById(canvas.dataset.source || '');
        if (!source || Chart.getChart(canvas)) {
            return;
        }
        const data = JSON.parse(source.textContent || '{}');
        const ink = color('chart-ink');
        const bar = {
            maxBarThickness: 16,
            borderRadius: 4,
            borderSkipped: 'start',
            categoryPercentage: 0.7,
            barPercentage: 0.85,
        };

        new Chart(canvas, {
            type: 'bar',
            data: {
                labels: data.labels,
                datasets: [
                    { label: 'Витрати', data: data.expenses, backgroundColor: color('expense'), ...bar },
                    { label: 'Надходження', data: data.income, backgroundColor: color('income'), ...bar },
                ],
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: reducedMotion ? false : undefined,
                // One tooltip lists both series of the month under the pointer.
                interaction: { mode: 'index', intersect: false },
                scales: {
                    x: {
                        grid: { display: false },
                        border: { color: color('chart-axis') },
                        ticks: { color: ink },
                    },
                    y: {
                        beginAtZero: true,
                        border: { display: false },
                        grid: { color: color('chart-grid') },
                        ticks: { color: ink, maxTicksLimit: 5, callback: (value) => compact.format(value) },
                    },
                },
                plugins: {
                    legend: {
                        position: 'top',
                        align: 'start',
                        labels: { color: ink, boxWidth: 12, boxHeight: 12 },
                    },
                    tooltip: {
                        boxWidth: 12,
                        boxHeight: 2,
                        callbacks: {
                            title: (items) => data.titles[items[0].dataIndex],
                            label: (item) => ` ${money.format(item.raw)} грн — ${item.dataset.label.toLowerCase()}`,
                            footer: (items) => {
                                const index = items[0].dataIndex;
                                return `Сальдо: ${signed(data.income[index] - data.expenses[index])}`;
                            },
                        },
                    },
                },
                onClick: (event, elements) => {
                    const url = elements.length > 0 ? data.urls[elements[0].index] : null;
                    if (url) {
                        window.location.assign(url);
                    }
                },
                onHover: (event, elements) => {
                    event.native.target.style.cursor = elements.length > 0 ? 'pointer' : 'default';
                },
            },
        });
    }

    function init(root) {
        root.querySelectorAll('canvas[data-chart="trend"]').forEach(trend);
    }

    init(document);
    // Results replaced by htmx bring new canvases.
    document.addEventListener('htmx:load', (event) => init(event.detail.elt));
})();
