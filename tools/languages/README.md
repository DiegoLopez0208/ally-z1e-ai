# Blood or Rust?

Three loops like the ones a CPU image scaler needs, written in [Blood](https://github.com/anomalyco/blood) 0.0.25 and Rust 1.97.1: BGRA to planar floats, sum of absolute differences, and a 3x3 convolution with ReLU over 384x224. Best of 1000 runs, in microseconds, on a Ryzen 5 5600H. All variants gave the same results.

| | planar | SAD | convolution |
|---|---|---|---|
| Blood, default | 28–29 | 147–159 | 25.5 |
| Blood, `@overflow(wrap)` | 28 | 86–91 | 25 |
| Rust indexed, default (SSE2) | 80–100 | 152–160 | 250–264 |
| Rust slices, default (SSE2) | 86–89 | 128–136 | 50–52 |
| Rust slices with overflow checks | 86–93 | 166–180 | 53–57 |
| Rust indexed, x86-64-v3 | 27–34 | 85 | 254–258 |
| **Rust slices, x86-64-v3** | **28** | **37** | **24.7** |

Blood wins with default settings because its compiler emitted AVX2 while Rust targets SSE2 unless told otherwise. With the same instructions and idiomatic code they tie in two loops and Rust is about 2.3 times faster in the third. Blood does vectorize the plain indexed convolution, which Rust does not.

This project uses Rust: same speed or better, a stable toolchain, and Windows API bindings. Blood calls itself pre-alpha.

```
cd rust
cargo run --release
RUSTFLAGS="-C target-cpu=x86-64-v3" cargo run --release
```
