$(function () {
    const $form = $('#booking-filter-form');
    const $results = $('#booking-results');
    const $sortBy = $form.find('input[name="sortBy"]');
    const $sortDirection = $form.find('input[name="sortDirection"]');
    let searchTimer;

    function syncSortInputs() {
        const $meta = $results.find('.booking-results-meta');
        if ($meta.length) {
            const sortBy = $meta.attr('data-sort-by');
            const sortDirection = $meta.attr('data-sort-direction');
            if (sortBy) $sortBy.val(sortBy);
            if (sortDirection) $sortDirection.val(sortDirection);
        }
    }

    function refreshResults(url, data) {
        $results.addClass('is-loading');
        $.ajax({
            url: url || $form.attr('action'),
            data: data !== undefined ? data : $form.serialize(),
            headers: { 'X-Requested-With': 'XMLHttpRequest' }
        }).done(function (html) {
            $results.html(html);
            syncSortInputs();
        }).always(function () {
            $results.removeClass('is-loading');
        });
    }

    $form.on('submit', function (event) {
        event.preventDefault();
        refreshResults();
    });

    $form.find('select').on('change', function () {
        refreshResults();
    });

    $form.find('input[type="search"]').on('input', function () {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(function () { refreshResults(); }, 300);
    });

    $('#clear-booking-filters').on('click', function () {
        $form.find('input[type="search"]').val('');
        $form.find('select').val('');
        $sortBy.val('BookingDate');
        $sortDirection.val('desc');
        refreshResults();
    });

    $(document).on('click', 'a[data-booking-results]', function (event) {
        event.preventDefault();
        refreshResults($(this).attr('href'), {});
    });
});
