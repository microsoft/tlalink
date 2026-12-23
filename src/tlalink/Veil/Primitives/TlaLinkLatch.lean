module
public import Veil

@[expose] public section
namespace TlaLinkLatch

def initial : String := "unset"

def trySetEnabled (status : String) (won : Bool) : Bool :=
  won == (status == "unset")

def trySet (status : String) (won : Bool) : String :=
  if won then "set" else status

def tryFailEnabled (status : String) (won : Bool) : Bool :=
  won == (status == "unset")

def tryFail (status : String) (won : Bool) : String :=
  if won then "failed" else status

def canWait (status : String) : Bool :=
  status != "unset"

def view (status : String) : String := status

end TlaLinkLatch
