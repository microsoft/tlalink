pub fn increment(value: u32, amount: u32) -> u32 {
    value + amount
}

pub async fn async_increment(value: u32) -> u32 {
    value + 1
}
