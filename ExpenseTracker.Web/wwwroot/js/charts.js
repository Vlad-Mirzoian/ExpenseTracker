// Charts of the overview and category views. The data comes from <script id="chart-data">;
// each <canvas data-series="..."> names its series and may fix its type with data-chart-type.
(() => {
    'use strict';

    const source = document.getElementById('chart-data');
    if (!source || typeof Chart === 'undefined') {
        return;
    }

    const series = JSON.parse(source.textContent || '{}');
    const palettes = {
        expense: ['#dc2626', '#14b8a6', '#7c3aed', '#eab308', '#16a34a', '#ea580c', '#2563eb', '#15803d', '#db2777', '#a855f7'],
        income: ['#2563eb', '#15803d', '#db2777', '#ea580c', '#16a34a', '#a855f7', '#0891b2', '#65a30d', '#c026d3', '#f59e0b'],
    };
    const money = new Intl.NumberFormat('uk-UA', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const charts = [];
    let switchableType = 'pie';

    function config(data, type, axisLabel) {
        const isPie = type === 'pie';
        return {
            type,
            data: {
                labels: data.labels,
                datasets: [{
                    label: data.kind === 'income' ? 'Надходження' : 'Витрати',
                    data: data.values,
                    backgroundColor: palettes[data.kind] || palettes.expense,
                    borderWidth: isPie ? 0 : 1,
                    hoverOffset: isPie ? 12 : 0,
                }],
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                plugins: {
                    legend: { display: isPie, position: 'bottom' },
                    tooltip: { callbacks: { label: (item) => `${item.label}: ${money.format(item.raw)} грн` } },
                },
                scales: isPie ? {} : {
                    y: { beginAtZero: true, title: { display: true, text: 'Сума, грн' } },
                    x: { title: { display: Boolean(axisLabel), text: axisLabel || '' } },
                },
            },
        };
    }

    function render() {
        charts.splice(0).forEach((chart) => chart.destroy());
        document.querySelectorAll('canvas[data-series]').forEach((canvas) => {
            const data = series[canvas.dataset.series];
            if (!data || data.values.length === 0) {
                return;
            }
            const type = canvas.dataset.chartType || switchableType;
            charts.push(new Chart(canvas, config(data, type, canvas.dataset.axisLabel)));
        });
    }

    document.querySelectorAll('[data-action="toggle-chart-type"]').forEach((button) => {
        button.addEventListener('click', () => {
            switchableType = switchableType === 'pie' ? 'bar' : 'pie';
            render();
        });
    });

    render();
})();
