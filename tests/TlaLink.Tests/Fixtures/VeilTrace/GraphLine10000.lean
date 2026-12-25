module
public import Veil

veil module GraphLine10000
individual count : Nat
#gen_state
after_init {
  count := 0
}
action advance {
  require count < 9999
  count := count + 1
}
#gen_spec
end GraphLine10000
