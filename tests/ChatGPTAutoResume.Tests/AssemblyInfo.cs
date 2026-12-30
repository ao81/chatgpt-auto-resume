// E2Eテストは画面とクリップボードを共有するため、同時に実行しない。
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
